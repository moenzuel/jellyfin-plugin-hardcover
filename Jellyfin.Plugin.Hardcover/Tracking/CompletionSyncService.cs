using System.Collections.Concurrent;
using System.Globalization;
using Jellyfin.Plugin.Hardcover.Configuration;
using Jellyfin.Plugin.Hardcover.Hardcover;
using Jellyfin.Plugin.Hardcover.Providers;
using MediaBrowser.Controller.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Tracking;

/// <summary>
/// Result of attempting to sync a single item's state to Hardcover.
/// </summary>
public enum SyncOutcome
{
    /// <summary>
    /// Skipped because user tracking is disabled, unconfigured, or no state change was needed.
    /// </summary>
    Skipped = 0,

    /// <summary>
    /// Item could not be matched to a Hardcover catalog book.
    /// </summary>
    NotMatched = 1,

    /// <summary>
    /// Item was marked as Currently Reading (and/or progress updated) on Hardcover.
    /// </summary>
    MarkedCurrentlyReading = 2,

    /// <summary>
    /// Item was marked as Read (completed) on Hardcover.
    /// </summary>
    MarkedRead = 3,

    /// <summary>
    /// Hardcover API call failed.
    /// </summary>
    Failed = 4,
}

/// <summary>
/// Snapshot of a Jellyfin book or audiobook item's progress/completion state for syncing.
/// </summary>
public sealed record ItemProgressSnapshot
{
    /// <summary>
    /// Gets the Jellyfin item ID.
    /// </summary>
    public required Guid ItemId { get; init; }

    /// <summary>
    /// Gets the item title (album title for audiobooks when available).
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the optional author name.
    /// </summary>
    public string? Author { get; init; }

    /// <summary>
    /// Gets the optional production/release year.
    /// </summary>
    public int? Year { get; init; }

    /// <summary>
    /// Gets a value indicating whether the item is an audiobook.
    /// </summary>
    public bool IsAudioBook { get; init; }

    /// <summary>
    /// Gets Jellyfin's provider IDs on the item.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProviderIds { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets a value indicating whether Jellyfin considers the item Played/completed.
    /// </summary>
    public bool IsPlayed { get; init; }

    /// <summary>
    /// Gets the current playback position in ticks (if any).
    /// </summary>
    public long PlaybackPositionTicks { get; init; }

    /// <summary>
    /// Gets the item runtime in ticks (for audiobooks).
    /// </summary>
    public long? RunTimeTicks { get; init; }

    /// <summary>
    /// Builds an <see cref="ItemProgressSnapshot"/> from a Jellyfin <see cref="BaseItem"/> and user state.
    /// </summary>
    /// <param name="item">Jellyfin Book or AudioBook.</param>
    /// <param name="isPlayed">Whether user has marked/reached Played.</param>
    /// <param name="playbackPositionTicks">Current playback position in ticks.</param>
    /// <returns>Normalized snapshot.</returns>
    public static ItemProgressSnapshot FromBaseItem(BaseItem item, bool isPlayed, long playbackPositionTicks)
    {
        var isAudioBook = item is AudioBook;
        var title = item is AudioBook ab && !string.IsNullOrWhiteSpace(ab.Album) ? ab.Album : item.Name;
        var author = item is AudioBook audioBook
            ? audioBook.AlbumArtists.Concat(audioBook.Artists).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))
              ?? BookTitleMatcher.InferAuthorFromPath(item.Path)
            : BookTitleMatcher.InferAuthorFromPath(item.Path);

        var providerIds = item.ProviderIds is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(item.ProviderIds, StringComparer.OrdinalIgnoreCase);

        return new ItemProgressSnapshot
        {
            ItemId = item.Id,
            Title = title ?? string.Empty,
            Author = author,
            Year = item.ProductionYear,
            IsAudioBook = isAudioBook,
            ProviderIds = providerIds,
            IsPlayed = isPlayed,
            PlaybackPositionTicks = playbackPositionTicks,
            RunTimeTicks = item.RunTimeTicks,
        };
    }
}

/// <summary>
/// Core orchestration service that syncs Jellyfin book/audiobook progress and completions with Hardcover.
/// </summary>
public sealed class CompletionSyncService
{
    private readonly IHardcoverClient _client;
    private readonly IHardcoverAuthProvider _authProvider;
    private readonly Func<PluginConfiguration?> _configAccessor;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CompletionSyncService> _logger;

    private readonly ConcurrentDictionary<Guid, (HardcoverUserIdentity Identity, DateTimeOffset CachedAt)> _identityCache = new();
    private readonly ConcurrentDictionary<(Guid UserId, Guid ItemId), DateTimeOffset> _lastProgressSync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CompletionSyncService"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="logger">Logger instance.</param>
    public CompletionSyncService(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        ILogger<CompletionSyncService> logger)
        : this(client, authProvider, () => Plugin.Instance?.Configuration, TimeProvider.System, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CompletionSyncService"/> class with injectable dependencies for testing.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="configAccessor">Plugin configuration accessor.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <param name="logger">Logger instance.</param>
    public CompletionSyncService(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        Func<PluginConfiguration?> configAccessor,
        TimeProvider timeProvider,
        ILogger<CompletionSyncService> logger)
    {
        _client = client;
        _authProvider = authProvider;
        _configAccessor = configAccessor;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Synchronizes a single Jellyfin item's playback/completion state to Hardcover for the given user.
    /// </summary>
    /// <param name="jellyfinUserId">Jellyfin user ID.</param>
    /// <param name="snapshot">Item progress snapshot.</param>
    /// <param name="forceProgressSync">If true, bypasses the per-item progress throttle (e.g., on scheduled sync).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Outcome of the sync attempt.</returns>
    public async Task<SyncOutcome> SyncItemStateAsync(
        Guid jellyfinUserId,
        ItemProgressSnapshot snapshot,
        bool forceProgressSync,
        CancellationToken cancellationToken)
    {
        var config = _configAccessor();
        var userConfig = config?.GetUserConfig(jellyfinUserId);
        if (config is null || userConfig is null || !userConfig.EnableTracking)
        {
            return SyncOutcome.Skipped;
        }

        var credentials = await _authProvider.GetUserCredentialsAsync(jellyfinUserId, cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return SyncOutcome.Skipped;
        }

        var threshold = Math.Clamp(config.CompletionThresholdPercent, 50, 100) / 100.0;
        var fraction = ComputePlaybackFraction(snapshot);
        var isCompleted = snapshot.IsPlayed || (fraction.HasValue && fraction.Value >= threshold);

        if (isCompleted && !userConfig.SyncCompletions)
        {
            return SyncOutcome.Skipped;
        }

        if (!isCompleted && (!userConfig.SyncCurrentlyReading || snapshot.PlaybackPositionTicks <= 0))
        {
            return SyncOutcome.Skipped;
        }

        if (!isCompleted && !forceProgressSync && IsThrottled(jellyfinUserId, snapshot.ItemId, config.ProgressSyncIntervalMinutes))
        {
            return SyncOutcome.Skipped;
        }

        var identity = await ResolveUserIdentityAsync(jellyfinUserId, credentials, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            _logger.LogWarning("Could not resolve Hardcover identity for Jellyfin user {UserId}; check API token", jellyfinUserId);
            return SyncOutcome.Failed;
        }

        var hardcoverBook = await HardcoverMetadataMapper.ResolveBookAsync(
            _client,
            credentials,
            snapshot.ProviderIds,
            snapshot.Title,
            snapshot.Author,
            snapshot.Year,
            cancellationToken).ConfigureAwait(false);

        if (hardcoverBook is null)
        {
            _logger.LogDebug("Could not match '{Title}' to a Hardcover book for user {UserId}", snapshot.Title, jellyfinUserId);
            return SyncOutcome.NotMatched;
        }

        if (isCompleted)
        {
            return await MarkCompletedAsync(identity, hardcoverBook, userConfig, credentials, cancellationToken).ConfigureAwait(false);
        }

        return await UpdateInProgressAsync(
            jellyfinUserId,
            identity,
            snapshot,
            hardcoverBook,
            fraction,
            credentials,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pulls all Read books for a Jellyfin user from Hardcover so the caller can mark matching local items Played.
    /// </summary>
    /// <param name="jellyfinUserId">Jellyfin user ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Completed Hardcover books, or empty if disabled/unavailable.</returns>
    public async Task<IReadOnlyList<HardcoverCompletedBook>> GetHardcoverCompletedBooksAsync(
        Guid jellyfinUserId,
        CancellationToken cancellationToken)
    {
        var userConfig = _configAccessor()?.GetUserConfig(jellyfinUserId);
        if (userConfig is null || !userConfig.EnableTracking || !userConfig.PullReadFromHardcover)
        {
            return [];
        }

        var credentials = await _authProvider.GetUserCredentialsAsync(jellyfinUserId, cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return [];
        }

        var identity = await ResolveUserIdentityAsync(jellyfinUserId, credentials, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            return [];
        }

        return await _client.GetCompletedBooksAsync(identity.Id, credentials, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SyncOutcome> MarkCompletedAsync(
        HardcoverUserIdentity identity,
        HardcoverBook hardcoverBook,
        HardcoverUserConfig userConfig,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var existing = await _client.GetUserBookAsync(identity.Id, hardcoverBook.Id, credentials, cancellationToken).ConfigureAwait(false);
        if (existing is not null && existing.Status == HardcoverReadingStatus.Read && existing.ActiveRead is null)
        {
            return SyncOutcome.Skipped;
        }

        var updated = await _client.UpsertUserBookStatusAsync(
            identity.Id,
            hardcoverBook.Id,
            HardcoverReadingStatus.Read,
            credentials,
            cancellationToken).ConfigureAwait(false);

        if (updated is null)
        {
            return SyncOutcome.Failed;
        }

        if (userConfig.RecordFinishedDate)
        {
            var finishedDate = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
            await _client.RecordCompletedReadAsync(updated, finishedDate, credentials, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation(
            "Marked '{Title}' (Hardcover #{BookId}) as Read for Hardcover user '{Username}'",
            hardcoverBook.Title,
            hardcoverBook.Id,
            identity.Username);

        return SyncOutcome.MarkedRead;
    }

    private async Task<SyncOutcome> UpdateInProgressAsync(
        Guid jellyfinUserId,
        HardcoverUserIdentity identity,
        ItemProgressSnapshot snapshot,
        HardcoverBook hardcoverBook,
        double? fraction,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var existing = await _client.GetUserBookAsync(identity.Id, hardcoverBook.Id, credentials, cancellationToken).ConfigureAwait(false);

        // Don't automatically downgrade a book that is already marked Read unless user starts a fresh listen/read explicitly.
        if (existing?.Status == HardcoverReadingStatus.Read)
        {
            return SyncOutcome.Skipped;
        }

        var entry = existing;
        if (entry is null || entry.Status != HardcoverReadingStatus.CurrentlyReading)
        {
            entry = await _client.UpsertUserBookStatusAsync(
                identity.Id,
                hardcoverBook.Id,
                HardcoverReadingStatus.CurrentlyReading,
                credentials,
                cancellationToken).ConfigureAwait(false);
        }

        if (entry is null)
        {
            return SyncOutcome.Failed;
        }

        if (snapshot.IsAudioBook && fraction.HasValue && snapshot.RunTimeTicks is > 0)
        {
            var totalSeconds = entry.ActiveRead?.EditionAudioSeconds
                ?? hardcoverBook.AudioSeconds
                ?? (long)TimeSpan.FromTicks(snapshot.RunTimeTicks.Value).TotalSeconds;

            if (totalSeconds > 120)
            {
                // Cap slightly short of the very end so only an actual completion finishes the read.
                var targetSeconds = (int)Math.Min(Math.Round(fraction.Value * totalSeconds), totalSeconds - 60);
                var currentSeconds = entry.ActiveRead?.ProgressSeconds;
                if (targetSeconds > 0 && (!currentSeconds.HasValue || Math.Abs(currentSeconds.Value - targetSeconds) >= 60))
                {
                    await _client.UpdateAudioProgressAsync(
                        entry,
                        targetSeconds,
                        _timeProvider.GetUtcNow(),
                        credentials,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }

        _lastProgressSync[(jellyfinUserId, snapshot.ItemId)] = _timeProvider.GetUtcNow();

        _logger.LogDebug(
            "Synced in-progress state for '{Title}' (Hardcover #{BookId}, user '{Username}')",
            hardcoverBook.Title,
            hardcoverBook.Id,
            identity.Username);

        return SyncOutcome.MarkedCurrentlyReading;
    }

    private async Task<HardcoverUserIdentity?> ResolveUserIdentityAsync(
        Guid jellyfinUserId,
        HardcoverAuthCredentials credentials,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        if (_identityCache.TryGetValue(jellyfinUserId, out var cached) && now - cached.CachedAt < TimeSpan.FromHours(1))
        {
            return cached.Identity;
        }

        var identity = await _client.GetMeAsync(credentials, cancellationToken).ConfigureAwait(false);
        if (identity is not null)
        {
            _identityCache[jellyfinUserId] = (identity, now);
        }

        return identity;
    }

    private bool IsThrottled(Guid userId, Guid itemId, int intervalMinutes)
    {
        if (intervalMinutes <= 0)
        {
            return false;
        }

        if (_lastProgressSync.TryGetValue((userId, itemId), out var lastSync))
        {
            return _timeProvider.GetUtcNow() - lastSync < TimeSpan.FromMinutes(intervalMinutes);
        }

        return false;
    }

    private static double? ComputePlaybackFraction(ItemProgressSnapshot snapshot)
    {
        if (snapshot.RunTimeTicks is not long runtime || runtime <= 0 || snapshot.PlaybackPositionTicks <= 0)
        {
            return null;
        }

        return Math.Clamp((double)snapshot.PlaybackPositionTicks / runtime, 0.0, 1.0);
    }

    /// <summary>
    /// Clears cached Hardcover user identities (e.g. after configuration updates).
    /// </summary>
    public void InvalidateIdentityCache() => _identityCache.Clear();
}
