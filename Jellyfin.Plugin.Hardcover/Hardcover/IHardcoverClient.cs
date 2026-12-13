namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// Client interface for Hardcover.app GraphQL API operations.
/// </summary>
public interface IHardcoverClient
{
    /// <summary>
    /// Fetches the authenticated user's identity from Hardcover.
    /// </summary>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>User identity, or <see langword="null"/> if authentication failed.</returns>
    Task<HardcoverUserIdentity?> GetMeAsync(HardcoverAuthCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Searches Hardcover's catalog for books matching a query string.
    /// </summary>
    /// <param name="query">Free-text query (title, title + author, or ISBN).</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching search hits.</returns>
    Task<IReadOnlyList<HardcoverSearchHit>> SearchBooksAsync(
        string query,
        int limit,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Fetches detailed book metadata by Hardcover book ID.
    /// </summary>
    /// <param name="bookId">Hardcover numeric book ID.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Book metadata or <see langword="null"/> if not found.</returns>
    Task<HardcoverBook?> GetBookByIdAsync(int bookId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches detailed book metadata by ISBN-10 or ISBN-13.
    /// </summary>
    /// <param name="isbn">Normalized ISBN-10 or ISBN-13.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Book metadata or <see langword="null"/> if not found.</returns>
    Task<HardcoverBook?> GetBookByIsbnAsync(string isbn, HardcoverAuthCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Searches Hardcover's catalog for authors matching a name query.
    /// </summary>
    /// <param name="query">Author name query.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching author search hits.</returns>
    Task<IReadOnlyList<HardcoverAuthorSearchHit>> SearchAuthorsAsync(
        string query,
        int limit,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Fetches detailed author metadata by Hardcover numeric author ID.
    /// </summary>
    /// <param name="authorId">Hardcover numeric author ID.</param>
    /// <param name="credentials">Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Author metadata or <see langword="null"/> if not found.</returns>
    Task<HardcoverAuthor?> GetAuthorByIdAsync(int authorId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches the user's existing library entry and active read session for a specific book.
    /// </summary>
    /// <param name="hardcoverUserId">Hardcover user ID.</param>
    /// <param name="bookId">Hardcover book ID.</param>
    /// <param name="credentials">User's Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Existing user book entry, or <see langword="null"/> if not in their library.</returns>
    Task<HardcoverUserBook?> GetUserBookAsync(
        int hardcoverUserId,
        int bookId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists all books marked as Read (<c>status_id: 3</c>) in the user's Hardcover library.
    /// </summary>
    /// <param name="hardcoverUserId">Hardcover user ID.</param>
    /// <param name="credentials">User's Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Completed book entries.</returns>
    Task<IReadOnlyList<HardcoverCompletedBook>> GetCompletedBooksAsync(
        int hardcoverUserId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates or updates a user's Hardcover library entry to the target reading status.
    /// </summary>
    /// <param name="hardcoverUserId">Hardcover user ID.</param>
    /// <param name="bookId">Hardcover book ID.</param>
    /// <param name="status">Desired reading status.</param>
    /// <param name="credentials">User's Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated user book entry.</returns>
    Task<HardcoverUserBook?> UpsertUserBookStatusAsync(
        int hardcoverUserId,
        int bookId,
        HardcoverReadingStatus status,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates or creates an active reading session's audiobook progress in seconds.
    /// </summary>
    /// <param name="userBook">The user's library entry.</param>
    /// <param name="progressSeconds">Progress in seconds.</param>
    /// <param name="timestamp">Timestamp of progress update.</param>
    /// <param name="credentials">User's Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the update succeeded.</returns>
    Task<bool> UpdateAudioProgressAsync(
        HardcoverUserBook userBook,
        int progressSeconds,
        DateTimeOffset timestamp,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks the active reading session finished (or records a completed read session with today's finish date).
    /// </summary>
    /// <param name="userBook">The user's library entry.</param>
    /// <param name="finishedDate">Completion date.</param>
    /// <param name="credentials">User's Hardcover credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the mutation succeeded.</returns>
    Task<bool> RecordCompletedReadAsync(
        HardcoverUserBook userBook,
        DateOnly finishedDate,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken);
}
