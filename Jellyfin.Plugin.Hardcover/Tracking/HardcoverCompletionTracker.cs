using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Tracking;

/// <summary>
/// Hosted service that listens to Jellyfin's <see cref="IUserDataManager.UserDataSaved"/> events
/// and syncs book/audiobook progress and completions to Hardcover in the background.
/// </summary>
public sealed class HardcoverCompletionTracker : IHostedService, IDisposable
{
    private readonly IUserDataManager _userDataManager;
    private readonly CompletionSyncService _syncService;
    private readonly ILogger<HardcoverCompletionTracker> _logger;
    private CancellationTokenSource? _shutdownCts;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverCompletionTracker"/> class.
    /// </summary>
    /// <param name="userDataManager">Jellyfin user data manager.</param>
    /// <param name="syncService">Hardcover completion sync service.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverCompletionTracker(
        IUserDataManager userDataManager,
        CompletionSyncService syncService,
        ILogger<HardcoverCompletionTracker> logger)
    {
        _userDataManager = userDataManager;
        _syncService = syncService;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _shutdownCts?.Dispose();
        _shutdownCts = new CancellationTokenSource();
        _userDataManager.UserDataSaved += OnUserDataSaved;
        _logger.LogInformation("Hardcover completion tracker started");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        if (_shutdownCts is not null)
        {
            await _shutdownCts.CancelAsync().ConfigureAwait(false);
            _shutdownCts.Dispose();
            _shutdownCts = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        _shutdownCts?.Dispose();
        _shutdownCts = null;
    }

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e)
    {
        if (e.Item is not (Book or AudioBook) || e.UserData is null)
        {
            return;
        }

        // Ignore unrelated updates (e.g., favorite toggles or import events) to prevent unnecessary API calls.
        if (e.SaveReason is not (
            UserDataSaveReason.PlaybackFinished
            or UserDataSaveReason.PlaybackProgress
            or UserDataSaveReason.PlaybackStart
            or UserDataSaveReason.TogglePlayed))
        {
            return;
        }

        var snapshot = ItemProgressSnapshot.FromBaseItem(
            e.Item,
            e.UserData.Played,
            e.UserData.PlaybackPositionTicks);

        var userId = e.UserId;
        var force = e.SaveReason is UserDataSaveReason.PlaybackFinished or UserDataSaveReason.TogglePlayed;
        var token = _shutdownCts?.Token ?? CancellationToken.None;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await _syncService.SyncItemStateAsync(userId, snapshot, force, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Server shutting down.
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unhandled error syncing '{Title}' to Hardcover for user {UserId}", snapshot.Title, userId);
                }
            },
            token);
    }
}
