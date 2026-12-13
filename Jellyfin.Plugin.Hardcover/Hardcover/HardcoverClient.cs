using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// GraphQL HTTP client for Hardcover.app (<c>https://api.hardcover.app/v1/graphql</c>).
/// </summary>
public sealed class HardcoverClient : IHardcoverClient
{
    /// <summary>
    /// Named HTTP client key registered in DI with rate limiting.
    /// </summary>
    public const string HttpClientName = "HardcoverApi";

    private static readonly Uri GraphQlEndpoint = new("https://api.hardcover.app/v1/graphql");

    private const string BookFieldsFragment = """
        id
        title
        subtitle
        slug
        description
        release_date
        release_year
        rating
        pages
        audio_seconds
        cached_image
        image { url }
        cached_tags
        contributions {
          contribution
          author { id name }
        }
        book_series {
          position
          series { name }
        }
        editions(limit: 10) {
          id
          isbn_13
          isbn_10
          asin
          audio_seconds
          pages
          image { url }
        }
        """;

    private const string AuthorFieldsFragment = """
        id
        name
        slug
        bio
        born_date
        born_year
        death_date
        death_year
        location
        cached_image
        image { url }
        alternate_names
        """;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HardcoverClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverClient(IHttpClientFactory httpClientFactory, ILogger<HardcoverClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<HardcoverUserIdentity?> GetMeAsync(
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var data = await ExecuteQueryAsync(
            "{ me { id username } }",
            new JsonObject(),
            credentials,
            cancellationToken).ConfigureAwait(false);

        var meNode = UnwrapSingleOrFirst(data?["me"]);
        if (meNode is null || !TryGetInt(meNode["id"], out var id))
        {
            return null;
        }

        var username = meNode["username"]?.GetValue<string>() ?? string.Empty;
        return new HardcoverUserIdentity(id, username);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<HardcoverSearchHit>> SearchBooksAsync(
        string query,
        int limit,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var clampedLimit = Math.Clamp(limit, 1, 25);
        var data = await ExecuteQueryAsync(
            "query($q: String!, $perPage: Int!) { search(query: $q, query_type: \"Book\", per_page: $perPage, page: 1) { results } }",
            new JsonObject
            {
                ["q"] = query.Trim(),
                ["perPage"] = clampedLimit,
            },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var resultsNode = data?["search"]?["results"];
        if (resultsNode is JsonValue rawValue && rawValue.TryGetValue<string>(out var rawJson))
        {
            try
            {
                resultsNode = JsonNode.Parse(rawJson);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to parse Hardcover search results JSON for query '{Query}'", query);
                return [];
            }
        }

        var hitsArray = resultsNode?["hits"] as JsonArray;
        if (hitsArray is null || hitsArray.Count == 0)
        {
            return [];
        }

        var hits = new List<HardcoverSearchHit>(hitsArray.Count);
        foreach (var hitNode in hitsArray)
        {
            var doc = hitNode?["document"];
            if (doc is null || !TryGetInt(doc["id"], out var id))
            {
                continue;
            }

            var title = GetString(doc["title"]);
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var authors = ExtractStringArray(doc["author_names"]);
            var isbns = ExtractStringArray(doc["isbns"]);
            var imageUrl = GetString(doc["image"]?["url"]) ?? GetString(doc["cached_image"]?["url"]);

            hits.Add(new HardcoverSearchHit
            {
                Id = id,
                Title = title,
                Slug = GetString(doc["slug"]),
                Authors = authors,
                ReleaseYear = TryGetInt(doc["release_year"], out var releaseYear) ? releaseYear : null,
                ImageUrl = imageUrl,
                AudioSeconds = TryGetLong(doc["audio_seconds"], out var audioSeconds) && audioSeconds > 0 ? audioSeconds : null,
                Description = GetString(doc["description"]),
                Isbns = isbns,
            });
        }

        return hits;
    }

    /// <inheritdoc />
    public async Task<HardcoverBook?> GetBookByIdAsync(
        int bookId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (bookId <= 0)
        {
            return null;
        }

        var query = $"query($id: Int!) {{ books(where: {{ id: {{ _eq: $id }} }}, limit: 1) {{ {BookFieldsFragment} }} }}";
        var data = await ExecuteQueryAsync(
            query,
            new JsonObject { ["id"] = bookId },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var bookNode = (data?["books"] as JsonArray)?.FirstOrDefault();
        return bookNode is null ? null : ParseBook(bookNode);
    }

    /// <inheritdoc />
    public async Task<HardcoverBook?> GetBookByIsbnAsync(
        string isbn,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var normalized = BookTitleMatcher.NormalizeIsbn(isbn);
        if (normalized is null)
        {
            return null;
        }

        var isbnField = normalized.Length == 13 ? "isbn_13" : "isbn_10";
        var query = $"query($isbn: String!) {{ books(where: {{ editions: {{ {isbnField}: {{ _eq: $isbn }} }} }}, limit: 1) {{ {BookFieldsFragment} }} }}";
        var data = await ExecuteQueryAsync(
            query,
            new JsonObject { ["isbn"] = normalized },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var bookNode = (data?["books"] as JsonArray)?.FirstOrDefault();
        return bookNode is null ? null : ParseBook(bookNode);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<HardcoverAuthorSearchHit>> SearchAuthorsAsync(
        string query,
        int limit,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var clampedLimit = Math.Clamp(limit, 1, 25);
        var data = await ExecuteQueryAsync(
            "query($q: String!, $perPage: Int!) { search(query: $q, query_type: \"Author\", per_page: $perPage, page: 1) { results } }",
            new JsonObject
            {
                ["q"] = query.Trim(),
                ["perPage"] = clampedLimit,
            },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var resultsNode = data?["search"]?["results"];
        if (resultsNode is JsonValue rawValue && rawValue.TryGetValue<string>(out var rawJson))
        {
            try
            {
                resultsNode = JsonNode.Parse(rawJson);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to parse Hardcover author search JSON for query '{Query}'", query);
                resultsNode = null;
            }
        }

        var hits = new List<HardcoverAuthorSearchHit>();
        if (resultsNode?["hits"] is JsonArray hitsArray)
        {
            foreach (var hitNode in hitsArray)
            {
                var doc = hitNode?["document"];
                if (doc is null || !TryGetInt(doc["id"], out var id))
                {
                    continue;
                }

                var name = GetString(doc["name"]);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var imageUrl = GetString(doc["image"]?["url"]) ?? GetString(doc["cached_image"]?["url"]);
                hits.Add(new HardcoverAuthorSearchHit
                {
                    Id = id,
                    Name = name,
                    Slug = GetString(doc["slug"]),
                    ImageUrl = imageUrl,
                    AlternateNames = ExtractStringArray(doc["alternate_names"]),
                });
            }
        }

        if (hits.Count > 0)
        {
            return hits;
        }

        // Fallback to direct authors table search in case Typesense search returned no hits.
        var fallbackQuery = $"query($pattern: String!, $limit: Int!) {{ authors(where: {{ name: {{ _ilike: $pattern }} }}, limit: $limit) {{ {AuthorFieldsFragment} }} }}";
        var fallbackData = await ExecuteQueryAsync(
            fallbackQuery,
            new JsonObject
            {
                ["pattern"] = $"%{query.Trim()}%",
                ["limit"] = clampedLimit,
            },
            credentials,
            cancellationToken).ConfigureAwait(false);

        if (fallbackData?["authors"] is JsonArray authorsArray)
        {
            foreach (var authorNode in authorsArray)
            {
                if (authorNode is null)
                {
                    continue;
                }

                var parsed = ParseAuthor(authorNode);
                if (parsed is not null)
                {
                    hits.Add(new HardcoverAuthorSearchHit
                    {
                        Id = parsed.Id,
                        Name = parsed.Name,
                        Slug = parsed.Slug,
                        ImageUrl = parsed.ImageUrl,
                        AlternateNames = parsed.AlternateNames,
                    });
                }
            }
        }

        return hits;
    }

    /// <inheritdoc />
    public async Task<HardcoverAuthor?> GetAuthorByIdAsync(
        int authorId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (authorId <= 0)
        {
            return null;
        }

        var query = $"query($id: Int!) {{ authors(where: {{ id: {{ _eq: $id }} }}, limit: 1) {{ {AuthorFieldsFragment} }} }}";
        var data = await ExecuteQueryAsync(
            query,
            new JsonObject { ["id"] = authorId },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var authorNode = (data?["authors"] as JsonArray)?.FirstOrDefault();
        return authorNode is null ? null : ParseAuthor(authorNode);
    }

    /// <inheritdoc />
    public async Task<HardcoverUserBook?> GetUserBookAsync(
        int hardcoverUserId,
        int bookId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var query = """
            query($u: Int!, $b: Int!) {
              user_books(where: { user_id: { _eq: $u }, book_id: { _eq: $b } }, limit: 1) {
                id
                book_id
                status_id
                user_book_reads(where: { finished_at: { _is_null: true } }, order_by: { id: desc }, limit: 1) {
                  id
                  progress_seconds
                  progress_pages
                  edition {
                    audio_seconds
                    pages
                  }
                }
              }
            }
            """;

        var data = await ExecuteQueryAsync(
            query,
            new JsonObject { ["u"] = hardcoverUserId, ["b"] = bookId },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var entryNode = (data?["user_books"] as JsonArray)?.FirstOrDefault();
        return entryNode is null ? null : ParseUserBook(entryNode);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<HardcoverCompletedBook>> GetCompletedBooksAsync(
        int hardcoverUserId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var query = """
            query($u: Int!) {
              user_books(where: { user_id: { _eq: $u }, status_id: { _eq: 3 } }) {
                id
                book_id
                book {
                  id
                  title
                  slug
                  editions(limit: 10) {
                    isbn_13
                    isbn_10
                  }
                }
              }
            }
            """;

        var data = await ExecuteQueryAsync(
            query,
            new JsonObject { ["u"] = hardcoverUserId },
            credentials,
            cancellationToken).ConfigureAwait(false);

        var array = data?["user_books"] as JsonArray;
        if (array is null || array.Count == 0)
        {
            return [];
        }

        var completed = new List<HardcoverCompletedBook>(array.Count);
        foreach (var node in array)
        {
            if (node is null
                || !TryGetInt(node["id"], out var userBookId)
                || !TryGetInt(node["book_id"], out var bookId))
            {
                continue;
            }

            var bookNode = node["book"];
            var title = GetString(bookNode?["title"]) ?? string.Empty;
            var slug = GetString(bookNode?["slug"]);
            var isbns = new List<string>();
            if (bookNode?["editions"] is JsonArray editions)
            {
                foreach (var ed in editions)
                {
                    if (GetString(ed?["isbn_13"]) is string i13)
                    {
                        isbns.Add(i13);
                    }

                    if (GetString(ed?["isbn_10"]) is string i10)
                    {
                        isbns.Add(i10);
                    }
                }
            }

            completed.Add(new HardcoverCompletedBook(userBookId, bookId, title, slug, isbns));
        }

        return completed;
    }

    /// <inheritdoc />
    public async Task<HardcoverUserBook?> UpsertUserBookStatusAsync(
        int hardcoverUserId,
        int bookId,
        HardcoverReadingStatus status,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var existing = await GetUserBookAsync(hardcoverUserId, bookId, credentials, cancellationToken).ConfigureAwait(false);
        var statusId = (int)status;

        if (existing is null)
        {
            var insertData = await ExecuteQueryAsync(
                "mutation($book: Int!, $status: Int!) { insert_user_book(object: { book_id: $book, status_id: $status }) { id error } }",
                new JsonObject { ["book"] = bookId, ["status"] = statusId },
                credentials,
                cancellationToken).ConfigureAwait(false);

            if (!CheckMutationResult(insertData?["insert_user_book"], "insert_user_book"))
            {
                return null;
            }

            return await GetUserBookAsync(hardcoverUserId, bookId, credentials, cancellationToken).ConfigureAwait(false);
        }

        if (existing.Status == status)
        {
            return existing;
        }

        var updateData = await ExecuteQueryAsync(
            "mutation($id: Int!, $status: Int!) { update_user_book(id: $id, object: { status_id: $status }) { id error } }",
            new JsonObject { ["id"] = existing.Id, ["status"] = statusId },
            credentials,
            cancellationToken).ConfigureAwait(false);

        if (!CheckMutationResult(updateData?["update_user_book"], "update_user_book"))
        {
            return null;
        }

        return await GetUserBookAsync(hardcoverUserId, bookId, credentials, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAudioProgressAsync(
        HardcoverUserBook userBook,
        int progressSeconds,
        DateTimeOffset timestamp,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (progressSeconds <= 0)
        {
            return false;
        }

        if (userBook.ActiveRead is not null)
        {
            var updateData = await ExecuteQueryAsync(
                "mutation($id: Int!, $s: Int!, $at: timestamptz) { update_user_book_read(id: $id, object: { progress_seconds: $s, action_at: $at }) { error } }",
                new JsonObject
                {
                    ["id"] = userBook.ActiveRead.Id,
                    ["s"] = progressSeconds,
                    ["at"] = timestamp.ToString("o", CultureInfo.InvariantCulture),
                },
                credentials,
                cancellationToken).ConfigureAwait(false);

            return CheckMutationResult(updateData?["update_user_book_read"], "update_user_book_read");
        }

        var insertData = await ExecuteQueryAsync(
            "mutation($id: Int!, $s: Int!, $day: date) { insert_user_book_read(user_book_id: $id, user_book_read: { progress_seconds: $s, started_at: $day }) { error } }",
            new JsonObject
            {
                ["id"] = userBook.Id,
                ["s"] = progressSeconds,
                ["day"] = timestamp.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            },
            credentials,
            cancellationToken).ConfigureAwait(false);

        return CheckMutationResult(insertData?["insert_user_book_read"], "insert_user_book_read");
    }

    /// <inheritdoc />
    public async Task<bool> RecordCompletedReadAsync(
        HardcoverUserBook userBook,
        DateOnly finishedDate,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var dayString = finishedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (userBook.ActiveRead is not null)
        {
            var updateData = await ExecuteQueryAsync(
                "mutation($id: Int!, $day: date) { update_user_book_read(id: $id, object: { finished_at: $day }) { error } }",
                new JsonObject
                {
                    ["id"] = userBook.ActiveRead.Id,
                    ["day"] = dayString,
                },
                credentials,
                cancellationToken).ConfigureAwait(false);

            return CheckMutationResult(updateData?["update_user_book_read"], "update_user_book_read");
        }

        var insertData = await ExecuteQueryAsync(
            "mutation($id: Int!, $day: date) { insert_user_book_read(user_book_id: $id, user_book_read: { finished_at: $day }) { error } }",
            new JsonObject
            {
                ["id"] = userBook.Id,
                ["day"] = dayString,
            },
            credentials,
            cancellationToken).ConfigureAwait(false);

        return CheckMutationResult(insertData?["insert_user_book_read"], "insert_user_book_read");
    }

    private async Task<JsonNode?> ExecuteQueryAsync(
        string query,
        JsonObject variables,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var payload = new JsonObject
        {
            ["query"] = query,
            ["variables"] = variables,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, GraphQlEndpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };

        var version = typeof(HardcoverClient).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        request.Headers.UserAgent.ParseAdd($"Jellyfin.Plugin.Hardcover/{version}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.BearerToken);

        var httpClient = _httpClientFactory.CreateClient(HttpClientName);
        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Hardcover API request failed with HTTP {StatusCode}: {Body}",
                (int)response.StatusCode,
                Truncate(body, 300));
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Hardcover API returned invalid JSON");
            return null;
        }

        if (root?["errors"] is JsonArray { Count: > 0 } errors)
        {
            var firstError = errors[0]?["message"]?.ToString() ?? "Unknown GraphQL error";
            _logger.LogWarning("Hardcover GraphQL error: {Error}", firstError);
            return null;
        }

        return root?["data"];
    }

    private bool CheckMutationResult(JsonNode? mutationNode, string operationName)
    {
        if (mutationNode is null)
        {
            _logger.LogWarning("Hardcover mutation {Operation} returned null response", operationName);
            return false;
        }

        var error = GetString(mutationNode["error"]);
        if (!string.IsNullOrEmpty(error))
        {
            _logger.LogWarning("Hardcover mutation {Operation} failed: {Error}", operationName, error);
            return false;
        }

        return true;
    }

    private static HardcoverBook? ParseBook(JsonNode bookNode)
    {
        if (!TryGetInt(bookNode["id"], out var id))
        {
            return null;
        }

        var title = GetString(bookNode["title"]);
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var releaseDateStr = GetString(bookNode["release_date"]);
        DateTime? releaseDate = DateTime.TryParse(
            releaseDateStr,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsedDate)
            ? parsedDate
            : null;

        int? releaseYear = TryGetInt(bookNode["release_year"], out var parsedYear)
            ? parsedYear
            : releaseDate?.Year;

        var imageUrl = GetString(bookNode["image"]?["url"]) ?? GetString(bookNode["cached_image"]?["url"]);

        var contributors = new List<HardcoverContributor>();
        if (bookNode["contributions"] is JsonArray contribArray)
        {
            foreach (var c in contribArray)
            {
                var name = GetString(c?["author"]?["name"]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    int? authorId = TryGetInt(c?["author"]?["id"], out var parsedAuthorId) && parsedAuthorId > 0
                        ? parsedAuthorId
                        : null;
                    contributors.Add(new HardcoverContributor(name, GetString(c?["contribution"]), authorId));
                }
            }
        }

        var series = new List<HardcoverSeriesInfo>();
        if (bookNode["book_series"] is JsonArray seriesArray)
        {
            foreach (var s in seriesArray)
            {
                var seriesName = GetString(s?["series"]?["name"]);
                if (!string.IsNullOrWhiteSpace(seriesName))
                {
                    float? position = TryGetFloat(s?["position"], out var pos) ? pos : null;
                    series.Add(new HardcoverSeriesInfo(seriesName, position));
                }
            }
        }

        var (genres, tags) = ParseCachedTags(bookNode["cached_tags"]);

        var editions = new List<HardcoverEdition>();
        if (bookNode["editions"] is JsonArray editionsArray)
        {
            foreach (var e in editionsArray)
            {
                if (e is null || !TryGetInt(e["id"], out var editionId))
                {
                    continue;
                }

                editions.Add(new HardcoverEdition(
                    editionId,
                    GetString(e["isbn_13"]),
                    GetString(e["isbn_10"]),
                    GetString(e["asin"]),
                    TryGetInt(e["audio_seconds"], out var edAudio) && edAudio > 0 ? edAudio : null,
                    TryGetInt(e["pages"], out var edPages) && edPages > 0 ? edPages : null,
                    GetString(e["image"]?["url"])));
            }
        }

        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            imageUrl = editions.Select(e => e.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
        }

        return new HardcoverBook
        {
            Id = id,
            Title = title,
            Subtitle = GetString(bookNode["subtitle"]),
            Slug = GetString(bookNode["slug"]),
            Description = GetString(bookNode["description"]),
            ReleaseDate = releaseDate,
            ReleaseYear = releaseYear,
            Rating = TryGetFloat(bookNode["rating"], out var rating) ? rating : null,
            ImageUrl = imageUrl,
            AudioSeconds = TryGetLong(bookNode["audio_seconds"], out var audioSeconds) && audioSeconds > 0 ? audioSeconds : null,
            Pages = TryGetInt(bookNode["pages"], out var pages) && pages > 0 ? pages : null,
            Contributors = contributors,
            Series = series,
            Genres = genres,
            Tags = tags,
            Editions = editions,
        };
    }

    private static (IReadOnlyList<string> Genres, IReadOnlyList<string> Tags) ParseCachedTags(JsonNode? cachedTagsNode)
    {
        if (cachedTagsNode is not JsonObject obj)
        {
            return ([], []);
        }

        var genres = new List<string>();
        var tags = new List<string>();

        foreach (var kvp in obj)
        {
            if (kvp.Value is not JsonArray arr)
            {
                continue;
            }

            var isGenre = kvp.Key.Equals("Genre", StringComparison.OrdinalIgnoreCase);
            foreach (var item in arr)
            {
                var tagName = item is JsonObject itemObj
                    ? GetString(itemObj["tag"])
                    : GetString(item);

                if (string.IsNullOrWhiteSpace(tagName))
                {
                    continue;
                }

                if (isGenre)
                {
                    if (!genres.Contains(tagName, StringComparer.OrdinalIgnoreCase))
                    {
                        genres.Add(tagName);
                    }
                }
                else if (!tags.Contains(tagName, StringComparer.OrdinalIgnoreCase))
                {
                    tags.Add(tagName);
                }
            }
        }

        return (genres, tags);
    }

    private static HardcoverUserBook? ParseUserBook(JsonNode entryNode)
    {
        if (!TryGetInt(entryNode["id"], out var id) || !TryGetInt(entryNode["book_id"], out var bookId))
        {
            return null;
        }

        var statusId = TryGetInt(entryNode["status_id"], out var parsedStatus) ? parsedStatus : 0;
        var status = Enum.IsDefined(typeof(HardcoverReadingStatus), statusId)
            ? (HardcoverReadingStatus)statusId
            : HardcoverReadingStatus.Unknown;

        HardcoverUserBookRead? activeRead = null;
        var readNode = (entryNode["user_book_reads"] as JsonArray)?.FirstOrDefault();
        if (readNode is not null && TryGetInt(readNode["id"], out var readId))
        {
            activeRead = new HardcoverUserBookRead(
                readId,
                TryGetInt(readNode["progress_seconds"], out var progSec) ? progSec : null,
                TryGetInt(readNode["progress_pages"], out var progPages) ? progPages : null,
                TryGetInt(readNode["edition"]?["audio_seconds"], out var edAudio) && edAudio > 0 ? edAudio : null,
                TryGetInt(readNode["edition"]?["pages"], out var edPages) && edPages > 0 ? edPages : null);
        }

        return new HardcoverUserBook(id, bookId, status, activeRead);
    }

    private static HardcoverAuthor? ParseAuthor(JsonNode authorNode)
    {
        if (!TryGetInt(authorNode["id"], out var id))
        {
            return null;
        }

        var name = GetString(authorNode["name"]);
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        DateTime? bornDate = ParseIsoDate(GetString(authorNode["born_date"]));
        DateTime? deathDate = ParseIsoDate(GetString(authorNode["death_date"]));
        int? bornYear = TryGetInt(authorNode["born_year"], out var parsedBornYear) ? parsedBornYear : bornDate?.Year;
        var imageUrl = GetString(authorNode["image"]?["url"]) ?? GetString(authorNode["cached_image"]?["url"]);

        return new HardcoverAuthor
        {
            Id = id,
            Name = name,
            Slug = GetString(authorNode["slug"]),
            Bio = GetString(authorNode["bio"]),
            BornDate = bornDate,
            BornYear = bornYear,
            DeathDate = deathDate,
            Location = GetString(authorNode["location"]),
            ImageUrl = imageUrl,
            AlternateNames = ExtractStringArray(authorNode["alternate_names"]),
        };
    }

    private static DateTime? ParseIsoDate(string? value) =>
        DateTime.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;

    private static JsonNode? UnwrapSingleOrFirst(JsonNode? node) =>
        node is JsonArray array ? array.FirstOrDefault() : node;

    private static string? GetString(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var str) && !string.IsNullOrWhiteSpace(str))
        {
            return str.Trim();
        }

        return null;
    }

    private static List<string> ExtractStringArray(JsonNode? node)
    {
        var result = new List<string>();
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (GetString(item) is string text)
                {
                    result.Add(text);
                }
            }
        }

        return result;
    }

    private static bool TryGetInt(JsonNode? node, out int result)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out result))
            {
                return true;
            }

            if (value.TryGetValue<long>(out var longVal) && longVal is >= int.MinValue and <= int.MaxValue)
            {
                result = (int)longVal;
                return true;
            }

            if (value.TryGetValue<double>(out var doubleVal))
            {
                result = (int)Math.Round(doubleVal);
                return true;
            }

            if (value.TryGetValue<string>(out var str)
                && int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryGetLong(JsonNode? node, out long result)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out result))
            {
                return true;
            }

            if (value.TryGetValue<double>(out var doubleVal))
            {
                result = (long)Math.Round(doubleVal);
                return true;
            }

            if (value.TryGetValue<string>(out var str)
                && long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryGetFloat(JsonNode? node, out float result)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out result))
            {
                return true;
            }

            if (value.TryGetValue<double>(out var doubleVal))
            {
                result = (float)doubleVal;
                return true;
            }

            if (value.TryGetValue<string>(out var str)
                && float.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength] + "...";
}
