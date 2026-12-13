using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Hardcover.Hardcover;
using Jellyfin.Plugin.Hardcover.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Tracking;

/// <summary>
/// Scheduled task that reconciles book and audiobook completions between Jellyfin and Hardcover.
/// Pushes locally completed items to Hardcover and optionally pulls Read items from Hardcover back into Jellyfin.
/// </summary>
public sealed class HardcoverSyncTask : IScheduledTask
{
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly CompletionSyncService _syncService;
    private readonly ILogger<HardcoverSyncTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverSyncTask"/> class.
    /// </summary>
    /// <param name="userManager">Jellyfin user manager.</param>
    /// <param name="libraryManager">Jellyfin library manager.</param>
    /// <param name="userDataManager">Jellyfin user data manager.</param>
    /// <param name="syncService">Hardcover completion sync service.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverSyncTask(
        IUserManager userManager,
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        CompletionSyncService syncService,
        ILogger<HardcoverSyncTask> logger)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _syncService = syncService;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Sync Hardcover Completions";

    /// <inheritdoc />
    public string Key => "HardcoverCompletionSync";

    /// <inheritdoc />
    public string Description => "Syncs completed books and audiobooks between Jellyfin and Hardcover.app for configured users.";

    /// <inheritdoc />
    public string Category => "Hardcover";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(6).Ticks,
        }
    ];

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || config.Users.Count == 0)
        {
            progress.Report(100);
            return;
        }

        var enabledUsers = config.Users
            .Where(u => u.EnableTracking && !string.IsNullOrWhiteSpace(u.ApiToken))
            .ToList();

        if (enabledUsers.Count == 0)
        {
            progress.Report(100);
            return;
        }

        var libraryItems = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Book, BaseItemKind.AudioBook],
            Recursive = true,
        });

        for (var i = 0; i < enabledUsers.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userConfig = enabledUsers[i];
            var user = _userManager.GetUserById(userConfig.JellyfinUserId);
            if (user is null)
            {
                continue;
            }

            // 1. Push locally played books/audiobooks to Hardcover.
            if (userConfig.SyncCompletions)
            {
                foreach (var item in libraryItems)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var userData = _userDataManager.GetUserData(user, item);
                    if (userData is null || !userData.Played)
                    {
                        continue;
                    }

                    var snapshot = ItemProgressSnapshot.FromBaseItem(item, isPlayed: true, userData.PlaybackPositionTicks);
                    await _syncService.SyncItemStateAsync(user.Id, snapshot, forceProgressSync: true, cancellationToken).ConfigureAwait(false);
                }
            }

            // 2. Optionally pull Read books from Hardcover and mark them Played in Jellyfin.
            if (userConfig.PullReadFromHardcover)
            {
                var hardcoverCompleted = await _syncService.GetHardcoverCompletedBooksAsync(user.Id, cancellationToken).ConfigureAwait(false);
                if (hardcoverCompleted.Count > 0)
                {
                    var completedIds = hardcoverCompleted.Select(b => b.BookId).ToHashSet();
                    var completedIsbns = hardcoverCompleted
                        .SelectMany(b => b.Isbns)
                        .Select(BookTitleMatcher.NormalizeIsbn)
                        .Where(isbn => isbn is not null)
                        .ToHashSet(StringComparer.Ordinal);

                    foreach (var item in libraryItems)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var userData = _userDataManager.GetUserData(user, item);
                        if (userData is null || userData.Played)
                        {
                            continue;
                        }

                        var matchedById = HardcoverMetadataMapper.ExtractHardcoverId(item.ProviderIds) is int hcId
                            && completedIds.Contains(hcId);
                        var matchedByIsbn = !matchedById
                            && HardcoverMetadataMapper.ExtractIsbn(item.ProviderIds) is string itemIsbn
                            && completedIsbns.Contains(itemIsbn);

                        if (matchedById || matchedByIsbn)
                        {
                            userData.Played = true;
                            _userDataManager.SaveUserData(user, item, userData, UserDataSaveReason.Import, cancellationToken);
                            _logger.LogInformation(
                                "Marked '{Title}' Played in Jellyfin for user '{User}' from Hardcover Read status",
                                item.Name,
                                user.Username);
                        }
                    }
                }
            }

            progress.Report(((double)(i + 1) / enabledUsers.Count) * 100.0);
        }

        progress.Report(100);
    }
}
