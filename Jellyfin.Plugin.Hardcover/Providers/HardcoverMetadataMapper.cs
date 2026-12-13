using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Maps Hardcover API models onto Jellyfin <see cref="Book"/>, <see cref="AudioBook"/>, and <see cref="RemoteSearchResult"/> objects.
/// </summary>
public static class HardcoverMetadataMapper
{
    /// <summary>
    /// Extracts a normalized ISBN from Jellyfin's <c>ProviderIds</c> if present.
    /// </summary>
    /// <param name="providerIds">Provider IDs dictionary.</param>
    /// <returns>Normalized ISBN or <see langword="null"/>.</returns>
    public static string? ExtractIsbn(IReadOnlyDictionary<string, string>? providerIds)
    {
        if (providerIds is null)
        {
            return null;
        }

        foreach (var key in new[] { "Isbn", "ISBN", "Isbn13", "ISBN13", "Isbn10", "ISBN10" })
        {
            if (providerIds.TryGetValue(key, out var raw))
            {
                var normalized = BookTitleMatcher.NormalizeIsbn(raw);
                if (normalized is not null)
                {
                    return normalized;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts a Hardcover numeric book ID from Jellyfin's <c>ProviderIds</c> if present.
    /// </summary>
    /// <param name="providerIds">Provider IDs dictionary.</param>
    /// <returns>Numeric book ID or <see langword="null"/>.</returns>
    public static int? ExtractHardcoverId(IReadOnlyDictionary<string, string>? providerIds)
    {
        if (providerIds is not null
            && providerIds.TryGetValue(HardcoverExternalId.ProviderKey, out var raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            && id > 0)
        {
            return id;
        }

        return null;
    }

    /// <summary>
    /// Resolves a <see cref="HardcoverBook"/> using Hardcover ID, ISBN, or search fallback.
    /// </summary>
    /// <param name="client">Hardcover client.</param>
    /// <param name="credentials">Hardcover API credentials.</param>
    /// <param name="providerIds">Existing provider IDs on the Jellyfin item.</param>
    /// <param name="title">Item title.</param>
    /// <param name="author">Optional author hint.</param>
    /// <param name="year">Optional publication year.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resolved book metadata or <see langword="null"/>.</returns>
    public static async Task<HardcoverBook?> ResolveBookAsync(
        IHardcoverClient client,
        HardcoverAuthCredentials credentials,
        IReadOnlyDictionary<string, string>? providerIds,
        string? title,
        string? author,
        int? year,
        CancellationToken cancellationToken)
    {
        if (ExtractHardcoverId(providerIds) is int existingId)
        {
            var byId = await client.GetBookByIdAsync(existingId, credentials, cancellationToken).ConfigureAwait(false);
            if (byId is not null)
            {
                return byId;
            }
        }

        var isbn = ExtractIsbn(providerIds);
        if (isbn is not null)
        {
            var byIsbn = await client.GetBookByIsbnAsync(isbn, credentials, cancellationToken).ConfigureAwait(false);
            if (byIsbn is not null)
            {
                return byIsbn;
            }
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var query = string.IsNullOrWhiteSpace(author) ? title : $"{title} {author}";
        var hits = await client.SearchBooksAsync(query, 10, credentials, cancellationToken).ConfigureAwait(false);
        var best = BookTitleMatcher.SelectBestMatch(hits, title, author, year, isbn);
        if (best is null)
        {
            return null;
        }

        return await client.GetBookByIdAsync(best.Id, credentials, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves a <see cref="HardcoverAuthor"/> by existing Hardcover ID or author name search.
    /// </summary>
    /// <param name="client">Hardcover client.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="providerIds">Existing provider IDs on the Jellyfin Person.</param>
    /// <param name="name">Author display name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resolved author metadata or <see langword="null"/>.</returns>
    public static async Task<HardcoverAuthor?> ResolveAuthorAsync(
        IHardcoverClient client,
        HardcoverAuthCredentials credentials,
        IReadOnlyDictionary<string, string>? providerIds,
        string? name,
        CancellationToken cancellationToken)
    {
        if (ExtractHardcoverId(providerIds) is int existingId)
        {
            var byId = await client.GetAuthorByIdAsync(existingId, credentials, cancellationToken).ConfigureAwait(false);
            if (byId is not null)
            {
                return byId;
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var hits = await client.SearchAuthorsAsync(name, 10, credentials, cancellationToken).ConfigureAwait(false);
        if (hits.Count == 0)
        {
            return null;
        }

        var normalizedTarget = BookTitleMatcher.Normalize(name);
        var best = hits.FirstOrDefault(h => string.Equals(BookTitleMatcher.Normalize(h.Name), normalizedTarget, StringComparison.Ordinal))
            ?? hits.FirstOrDefault(h => h.AlternateNames.Any(alt => string.Equals(BookTitleMatcher.Normalize(alt), normalizedTarget, StringComparison.Ordinal)))
            ?? hits[0];

        return await client.GetAuthorByIdAsync(best.Id, credentials, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Converts a <see cref="HardcoverAuthor"/> into a Jellyfin <see cref="MetadataResult{Person}"/>.
    /// </summary>
    /// <param name="author">Hardcover author metadata.</param>
    /// <returns>Populated Jellyfin person metadata result.</returns>
    public static MetadataResult<Person> ToPersonMetadataResult(HardcoverAuthor author)
    {
        var person = new Person
        {
            Name = author.Name,
            Overview = author.Bio,
            PremiereDate = author.BornDate,
            ProductionYear = author.BornYear,
            EndDate = author.DeathDate,
        };

        if (!string.IsNullOrWhiteSpace(author.Location))
        {
            person.ProductionLocations = [author.Location];
        }

        person.SetProviderId(HardcoverExternalId.ProviderKey, author.Id.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(author.Slug))
        {
            person.SetProviderId(HardcoverExternalId.SlugProviderKey, author.Slug);
        }

        return new MetadataResult<Person>
        {
            Item = person,
            HasMetadata = true,
        };
    }

    /// <summary>
    /// Converts a <see cref="HardcoverAuthorSearchHit"/> into a Jellyfin <see cref="RemoteSearchResult"/>.
    /// </summary>
    /// <param name="hit">Hardcover author search hit.</param>
    /// <returns>Remote search result for Jellyfin's Person Identify UI.</returns>
    public static RemoteSearchResult ToPersonRemoteSearchResult(HardcoverAuthorSearchHit hit)
    {
        var result = new RemoteSearchResult
        {
            Name = hit.Name,
            ImageUrl = hit.ImageUrl,
            SearchProviderName = HardcoverExternalId.ProviderKey,
        };

        result.SetProviderId(HardcoverExternalId.ProviderKey, hit.Id.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(hit.Slug))
        {
            result.SetProviderId(HardcoverExternalId.SlugProviderKey, hit.Slug);
        }

        return result;
    }

    /// <summary>
    /// Converts a <see cref="HardcoverBook"/> into a Jellyfin <see cref="MetadataResult{Book}"/>.
    /// </summary>
    /// <param name="hardcoverBook">Hardcover book metadata.</param>
    /// <returns>Populated Jellyfin metadata result.</returns>
    public static MetadataResult<Book> ToBookMetadataResult(HardcoverBook hardcoverBook)
    {
        var book = new Book
        {
            Name = hardcoverBook.Title,
            Overview = hardcoverBook.Description,
            PremiereDate = hardcoverBook.ReleaseDate,
            ProductionYear = hardcoverBook.ReleaseYear,
            CommunityRating = ScaleRatingToTen(hardcoverBook.Rating),
            Genres = hardcoverBook.Genres.ToArray(),
            Tags = hardcoverBook.Tags.ToArray(),
        };

        ApplyCommonMetadata(book, hardcoverBook);

        var primarySeries = hardcoverBook.Series.Count > 0 ? hardcoverBook.Series[0] : null;
        if (primarySeries is not null)
        {
            book.SeriesName = primarySeries.Name;
            if (primarySeries.Position.HasValue)
            {
                book.IndexNumber = (int)Math.Floor(primarySeries.Position.Value);
            }
        }

        var result = new MetadataResult<Book>
        {
            Item = book,
            HasMetadata = true,
        };

        PopulatePeople(result, hardcoverBook);
        return result;
    }

    /// <summary>
    /// Converts a <see cref="HardcoverBook"/> into a Jellyfin <see cref="MetadataResult{AudioBook}"/>.
    /// </summary>
    /// <param name="hardcoverBook">Hardcover book metadata.</param>
    /// <returns>Populated Jellyfin metadata result.</returns>
    public static MetadataResult<AudioBook> ToAudioBookMetadataResult(HardcoverBook hardcoverBook)
    {
        var authors = hardcoverBook.Contributors
            .Where(c => IsAuthorRole(c.Role))
            .Select(c => c.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (authors.Length == 0)
        {
            authors = hardcoverBook.Contributors
                .Select(c => c.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        var audioBook = new AudioBook
        {
            Name = hardcoverBook.Title,
            Album = hardcoverBook.Title,
            Overview = hardcoverBook.Description,
            PremiereDate = hardcoverBook.ReleaseDate,
            ProductionYear = hardcoverBook.ReleaseYear,
            CommunityRating = ScaleRatingToTen(hardcoverBook.Rating),
            Genres = hardcoverBook.Genres.ToArray(),
            Tags = hardcoverBook.Tags.ToArray(),
            Artists = authors,
            AlbumArtists = authors,
        };

        ApplyCommonMetadata(audioBook, hardcoverBook);

        var primarySeries = hardcoverBook.Series.Count > 0 ? hardcoverBook.Series[0] : null;
        if (primarySeries is not null)
        {
            audioBook.SeriesName = primarySeries.Name;
            if (primarySeries.Position.HasValue)
            {
                audioBook.IndexNumber = (int)Math.Floor(primarySeries.Position.Value);
            }
        }

        var result = new MetadataResult<AudioBook>
        {
            Item = audioBook,
            HasMetadata = true,
        };

        PopulatePeople(result, hardcoverBook);
        return result;
    }

    /// <summary>
    /// Converts a <see cref="HardcoverSearchHit"/> into a Jellyfin <see cref="RemoteSearchResult"/>.
    /// </summary>
    /// <param name="hit">Hardcover search hit.</param>
    /// <returns>Remote search result for Jellyfin's Identify UI.</returns>
    public static RemoteSearchResult ToRemoteSearchResult(HardcoverSearchHit hit)
    {
        var result = new RemoteSearchResult
        {
            Name = hit.Title,
            ProductionYear = hit.ReleaseYear,
            ImageUrl = hit.ImageUrl,
            Overview = hit.Description,
            SearchProviderName = HardcoverExternalId.ProviderKey,
        };

        result.SetProviderId(HardcoverExternalId.ProviderKey, hit.Id.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(hit.Slug))
        {
            result.SetProviderId(HardcoverExternalId.SlugProviderKey, hit.Slug);
        }

        return result;
    }

    private static void ApplyCommonMetadata(BaseItem item, HardcoverBook hardcoverBook)
    {
        item.SetProviderId(HardcoverExternalId.ProviderKey, hardcoverBook.Id.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(hardcoverBook.Slug))
        {
            item.SetProviderId(HardcoverExternalId.SlugProviderKey, hardcoverBook.Slug);
        }

        var isbn13 = hardcoverBook.Editions.Select(e => e.Isbn13).FirstOrDefault(i => !string.IsNullOrWhiteSpace(i));
        var isbn10 = hardcoverBook.Editions.Select(e => e.Isbn10).FirstOrDefault(i => !string.IsNullOrWhiteSpace(i));
        if (!string.IsNullOrWhiteSpace(isbn13))
        {
            item.SetProviderId("Isbn", isbn13);
        }
        else if (!string.IsNullOrWhiteSpace(isbn10))
        {
            item.SetProviderId("Isbn", isbn10);
        }
    }

    private static void PopulatePeople<TItem>(MetadataResult<TItem> result, HardcoverBook hardcoverBook)
        where TItem : BaseItem
    {
        foreach (var contributor in hardcoverBook.Contributors)
        {
            var kind = MapPersonKind(contributor.Role);
            var personInfo = new PersonInfo
            {
                Name = contributor.Name,
                Type = kind,
                Role = contributor.Role,
            };

            if (contributor.AuthorId is int authorId && authorId > 0)
            {
                personInfo.SetProviderId(HardcoverExternalId.ProviderKey, authorId.ToString(CultureInfo.InvariantCulture));
            }

            result.AddPerson(personInfo);
        }
    }

    private static PersonKind MapPersonKind(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return PersonKind.Author;
        }

        if (role.Contains("illustrator", StringComparison.OrdinalIgnoreCase))
        {
            return PersonKind.Illustrator;
        }

        if (role.Contains("translator", StringComparison.OrdinalIgnoreCase))
        {
            return PersonKind.Translator;
        }

        if (role.Contains("editor", StringComparison.OrdinalIgnoreCase))
        {
            return PersonKind.Editor;
        }

        return PersonKind.Author;
    }

    private static bool IsAuthorRole(string? role) =>
        string.IsNullOrWhiteSpace(role) || role.Contains("author", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Converts Hardcover's 0-5 star rating into Jellyfin's 0-10 CommunityRating scale.
    /// </summary>
    private static float? ScaleRatingToTen(float? fiveStarRating) =>
        fiveStarRating is > 0 and <= 5 ? MathF.Round(fiveStarRating.Value * 2f, 2) : null;
}
