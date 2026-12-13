using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// Hardcover reading status IDs matching Hardcover's GraphQL schema.
/// </summary>
public enum HardcoverReadingStatus
{
    /// <summary>
    /// Unknown or unset status.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Want to Read.
    /// </summary>
    WantToRead = 1,

    /// <summary>
    /// Currently Reading.
    /// </summary>
    CurrentlyReading = 2,

    /// <summary>
    /// Read / Finished.
    /// </summary>
    Read = 3,

    /// <summary>
    /// Paused.
    /// </summary>
    Paused = 4,

    /// <summary>
    /// Did Not Finish (DNF).
    /// </summary>
    DidNotFinish = 5,
}

/// <summary>
/// Represents a Hardcover contributor (author, illustrator, narrator, etc.).
/// </summary>
/// <param name="Name">Contributor display name.</param>
/// <param name="Role">Optional contribution role from Hardcover.</param>
/// <param name="AuthorId">Optional Hardcover numeric author ID.</param>
public sealed record HardcoverContributor(string Name, string? Role, int? AuthorId = null);

/// <summary>
/// Detailed Hardcover author metadata.
/// </summary>
public sealed record HardcoverAuthor
{
    /// <summary>
    /// Gets the Hardcover numeric author ID.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>
    /// Gets the author display name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the Hardcover URL slug (used for hardcover.app/authors/{slug}).
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the author biography.
    /// </summary>
    public string? Bio { get; init; }

    /// <summary>
    /// Gets the author's birth date if available.
    /// </summary>
    public DateTime? BornDate { get; init; }

    /// <summary>
    /// Gets the author's birth year if available.
    /// </summary>
    public int? BornYear { get; init; }

    /// <summary>
    /// Gets the author's death date if available.
    /// </summary>
    public DateTime? DeathDate { get; init; }

    /// <summary>
    /// Gets the author's location/place of birth if available.
    /// </summary>
    public string? Location { get; init; }

    /// <summary>
    /// Gets the author portrait URL if available.
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Gets alternate/pen names for the author.
    /// </summary>
    public IReadOnlyList<string> AlternateNames { get; init; } = [];
}

/// <summary>
/// A lightweight search result hit returned by Hardcover's author search query.
/// </summary>
public sealed record HardcoverAuthorSearchHit
{
    /// <summary>
    /// Gets the Hardcover numeric author ID.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>
    /// Gets the author display name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the Hardcover URL slug if returned.
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the portrait image URL if returned.
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Gets alternate names indexed on this hit.
    /// </summary>
    public IReadOnlyList<string> AlternateNames { get; init; } = [];
}

/// <summary>
/// Represents a book's placement in a Hardcover series.
/// </summary>
/// <param name="Name">Series name.</param>
/// <param name="Position">Optional numeric position within the series.</param>
public sealed record HardcoverSeriesInfo(string Name, float? Position);

/// <summary>
/// Represents a single edition of a book on Hardcover.
/// </summary>
/// <param name="Id">Edition ID.</param>
/// <param name="Isbn13">ISBN-13 if present.</param>
/// <param name="Isbn10">ISBN-10 if present.</param>
/// <param name="Asin">ASIN if present.</param>
/// <param name="AudioSeconds">Audiobook runtime in seconds if present.</param>
/// <param name="Pages">Page count if present.</param>
/// <param name="ImageUrl">Edition cover URL if present.</param>
public sealed record HardcoverEdition(
    int Id,
    string? Isbn13,
    string? Isbn10,
    string? Asin,
    int? AudioSeconds,
    int? Pages,
    string? ImageUrl);

/// <summary>
/// Detailed Hardcover book metadata.
/// </summary>
public sealed record HardcoverBook
{
    /// <summary>
    /// Gets the Hardcover numeric book ID.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>
    /// Gets the book title.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the optional subtitle.
    /// </summary>
    public string? Subtitle { get; init; }

    /// <summary>
    /// Gets the Hardcover URL slug (used for hardcover.app/books/{slug}).
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the book description / synopsis.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the release date if available.
    /// </summary>
    public DateTime? ReleaseDate { get; init; }

    /// <summary>
    /// Gets the release year if available.
    /// </summary>
    public int? ReleaseYear { get; init; }

    /// <summary>
    /// Gets the community average rating on Hardcover (0-5 scale).
    /// </summary>
    public float? Rating { get; init; }

    /// <summary>
    /// Gets the default cover image URL.
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Gets the default audiobook duration in seconds if available.
    /// </summary>
    public long? AudioSeconds { get; init; }

    /// <summary>
    /// Gets the default page count if available.
    /// </summary>
    public int? Pages { get; init; }

    /// <summary>
    /// Gets the contributors (authors, narrators, illustrators, etc.).
    /// </summary>
    public IReadOnlyList<HardcoverContributor> Contributors { get; init; } = [];

    /// <summary>
    /// Gets the series entries this book belongs to.
    /// </summary>
    public IReadOnlyList<HardcoverSeriesInfo> Series { get; init; } = [];

    /// <summary>
    /// Gets the genres extracted from Hardcover tags.
    /// </summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>
    /// Gets the non-genre descriptive tags (moods, content tags, etc.).
    /// </summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Gets known editions for ISBN/ASIN/audio length matching.
    /// </summary>
    public IReadOnlyList<HardcoverEdition> Editions { get; init; } = [];
}

/// <summary>
/// A lightweight search result hit returned by Hardcover's search query.
/// </summary>
public sealed record HardcoverSearchHit
{
    /// <summary>
    /// Gets the Hardcover book ID.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>
    /// Gets the book title.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the URL slug if returned.
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the author names.
    /// </summary>
    public IReadOnlyList<string> Authors { get; init; } = [];

    /// <summary>
    /// Gets the release year if available.
    /// </summary>
    public int? ReleaseYear { get; init; }

    /// <summary>
    /// Gets the cover image URL if available.
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Gets the audiobook duration in seconds if available.
    /// </summary>
    public long? AudioSeconds { get; init; }

    /// <summary>
    /// Gets the description if available.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets ISBN values indexed on this search hit.
    /// </summary>
    public IReadOnlyList<string> Isbns { get; init; } = [];
}

/// <summary>
/// Represents the authenticated Hardcover user identity.
/// </summary>
/// <param name="Id">Numeric Hardcover user ID.</param>
/// <param name="Username">Hardcover username.</param>
public sealed record HardcoverUserIdentity(int Id, string Username);

/// <summary>
/// Represents an active reading session (<c>user_book_reads</c>) on Hardcover.
/// </summary>
/// <param name="Id">Read session ID.</param>
/// <param name="ProgressSeconds">Progress in seconds for audiobook editions.</param>
/// <param name="ProgressPages">Progress in pages for text editions.</param>
/// <param name="EditionAudioSeconds">Edition audiobook length in seconds if set.</param>
/// <param name="EditionPages">Edition page count if set.</param>
public sealed record HardcoverUserBookRead(
    int Id,
    int? ProgressSeconds,
    int? ProgressPages,
    int? EditionAudioSeconds,
    int? EditionPages);

/// <summary>
/// Represents a user's library entry (<c>user_books</c>) on Hardcover.
/// </summary>
/// <param name="Id">User book entry ID.</param>
/// <param name="BookId">Catalog book ID.</param>
/// <param name="Status">Current reading status.</param>
/// <param name="ActiveRead">Most recent unfinished read session, if any.</param>
public sealed record HardcoverUserBook(
    int Id,
    int BookId,
    HardcoverReadingStatus Status,
    HardcoverUserBookRead? ActiveRead);

/// <summary>
/// Represents a completed book entry pulled from Hardcover for two-way reconciliation.
/// </summary>
/// <param name="UserBookId">User book entry ID.</param>
/// <param name="BookId">Catalog book ID.</param>
/// <param name="Title">Book title.</param>
/// <param name="Slug">Book slug if available.</param>
/// <param name="Isbns">Known edition ISBNs for fallback matching.</param>
public sealed record HardcoverCompletedBook(
    int UserBookId,
    int BookId,
    string Title,
    string? Slug,
    IReadOnlyList<string> Isbns);

/// <summary>
/// Authentication credentials resolved for a Hardcover API request.
/// Designed so personal API tokens work today and OAuth access tokens (with refresh) can be plugged in later.
/// </summary>
/// <param name="BearerToken">Raw bearer token (without the "Bearer " prefix).</param>
/// <param name="Scheme">Authentication mode that produced this token.</param>
public sealed record HardcoverAuthCredentials(
    string BearerToken,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] HardcoverAuthScheme Scheme);

/// <summary>
/// Supported Hardcover authentication schemes.
/// </summary>
public enum HardcoverAuthScheme
{
    /// <summary>
    /// Personal API token from hardcover.app/account/api.
    /// </summary>
    PersonalApiToken = 0,

    /// <summary>
    /// OAuth 2.0 device flow token (reserved for future implementation).
    /// </summary>
    OAuthDeviceFlow = 1,
}
