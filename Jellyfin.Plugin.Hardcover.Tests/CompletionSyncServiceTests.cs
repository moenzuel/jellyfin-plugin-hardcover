using Jellyfin.Plugin.Hardcover.Configuration;
using Jellyfin.Plugin.Hardcover.Hardcover;
using Jellyfin.Plugin.Hardcover.Providers;
using Jellyfin.Plugin.Hardcover.Tracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Hardcover.Tests;

public sealed class CompletionSyncServiceTests
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ItemId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task SyncItemStateAsync_MarksBookReadAndRecordsFinishDateWhenPlayed()
    {
        var fakeClient = new FakeHardcoverClient
        {
            BookById = new HardcoverBook { Id = 101, Title = "Dune" },
        };

        var config = CreateConfig();
        var service = CreateService(fakeClient, config);

        var snapshot = new ItemProgressSnapshot
        {
            ItemId = ItemId,
            Title = "Dune",
            IsPlayed = true,
            ProviderIds = new Dictionary<string, string> { [HardcoverExternalId.ProviderKey] = "101" },
        };

        var outcome = await service.SyncItemStateAsync(UserId, snapshot, forceProgressSync: true, CancellationToken.None);

        Assert.Equal(SyncOutcome.MarkedRead, outcome);
        Assert.Equal(HardcoverReadingStatus.Read, fakeClient.LastUpsertedStatus);
        Assert.True(fakeClient.RecordedFinishDate);
    }

    [Fact]
    public async Task SyncItemStateAsync_MarksAudioBookReadWhenThresholdReached()
    {
        var fakeClient = new FakeHardcoverClient
        {
            BookById = new HardcoverBook { Id = 101, Title = "Dune", AudioSeconds = 10000 },
        };

        var config = CreateConfig(thresholdPercent: 95);
        var service = CreateService(fakeClient, config);

        var runtimeTicks = TimeSpan.FromSeconds(10000).Ticks;
        var snapshot = new ItemProgressSnapshot
        {
            ItemId = ItemId,
            Title = "Dune",
            IsAudioBook = true,
            IsPlayed = false,
            RunTimeTicks = runtimeTicks,
            PlaybackPositionTicks = (long)(runtimeTicks * 0.96),
            ProviderIds = new Dictionary<string, string> { [HardcoverExternalId.ProviderKey] = "101" },
        };

        var outcome = await service.SyncItemStateAsync(UserId, snapshot, forceProgressSync: false, CancellationToken.None);

        Assert.Equal(SyncOutcome.MarkedRead, outcome);
        Assert.Equal(HardcoverReadingStatus.Read, fakeClient.LastUpsertedStatus);
    }

    [Fact]
    public async Task SyncItemStateAsync_MarksCurrentlyReadingAndUpdatesAudioProgress()
    {
        var fakeClient = new FakeHardcoverClient
        {
            BookById = new HardcoverBook { Id = 101, Title = "Dune", AudioSeconds = 10000 },
        };

        var config = CreateConfig();
        var service = CreateService(fakeClient, config);

        var runtimeTicks = TimeSpan.FromSeconds(10000).Ticks;
        var snapshot = new ItemProgressSnapshot
        {
            ItemId = ItemId,
            Title = "Dune",
            IsAudioBook = true,
            IsPlayed = false,
            RunTimeTicks = runtimeTicks,
            PlaybackPositionTicks = runtimeTicks / 2,
            ProviderIds = new Dictionary<string, string> { [HardcoverExternalId.ProviderKey] = "101" },
        };

        var outcome = await service.SyncItemStateAsync(UserId, snapshot, forceProgressSync: false, CancellationToken.None);

        Assert.Equal(SyncOutcome.MarkedCurrentlyReading, outcome);
        Assert.Equal(HardcoverReadingStatus.CurrentlyReading, fakeClient.LastUpsertedStatus);
        Assert.Equal(5000, fakeClient.LastAudioProgressSeconds);
    }

    [Fact]
    public async Task SyncItemStateAsync_SkipsUnconfiguredUsers()
    {
        var fakeClient = new FakeHardcoverClient();
        var config = new PluginConfiguration();
        var service = CreateService(fakeClient, config);

        var snapshot = new ItemProgressSnapshot
        {
            ItemId = ItemId,
            Title = "Dune",
            IsPlayed = true,
        };

        var outcome = await service.SyncItemStateAsync(UserId, snapshot, forceProgressSync: true, CancellationToken.None);

        Assert.Equal(SyncOutcome.Skipped, outcome);
        Assert.Null(fakeClient.LastUpsertedStatus);
    }

    [Fact]
    public async Task SyncItemStateAsync_DoesNotDowngradeAlreadyReadBookOnProgressEvent()
    {
        var fakeClient = new FakeHardcoverClient
        {
            BookById = new HardcoverBook { Id = 101, Title = "Dune", AudioSeconds = 10000 },
            ExistingUserBook = new HardcoverUserBook(900, 101, HardcoverReadingStatus.Read, null),
        };

        var config = CreateConfig();
        var service = CreateService(fakeClient, config);

        var runtimeTicks = TimeSpan.FromSeconds(10000).Ticks;
        var snapshot = new ItemProgressSnapshot
        {
            ItemId = ItemId,
            Title = "Dune",
            IsAudioBook = true,
            IsPlayed = false,
            RunTimeTicks = runtimeTicks,
            PlaybackPositionTicks = runtimeTicks / 4,
            ProviderIds = new Dictionary<string, string> { [HardcoverExternalId.ProviderKey] = "101" },
        };

        var outcome = await service.SyncItemStateAsync(UserId, snapshot, forceProgressSync: true, CancellationToken.None);

        Assert.Equal(SyncOutcome.Skipped, outcome);
        Assert.Null(fakeClient.LastUpsertedStatus);
    }

    private static PluginConfiguration CreateConfig(int thresholdPercent = 95) => new()
    {
        CompletionThresholdPercent = thresholdPercent,
        ProgressSyncIntervalMinutes = 15,
        Users =
        [
            new HardcoverUserConfig
            {
                JellyfinUserId = UserId,
                ApiToken = "Bearer hc_test_token",
                EnableTracking = true,
                SyncCurrentlyReading = true,
                SyncCompletions = true,
                RecordFinishedDate = true,
                PullReadFromHardcover = true,
            },
        ],
    };

    private static CompletionSyncService CreateService(FakeHardcoverClient client, PluginConfiguration config)
    {
        var auth = new PersonalApiTokenAuthProvider(() => config);
        return new CompletionSyncService(client, auth, () => config, TimeProvider.System, NullLogger<CompletionSyncService>.Instance);
    }

    private sealed class FakeHardcoverClient : IHardcoverClient
    {
        public HardcoverBook? BookById { get; set; }

        public HardcoverUserBook? ExistingUserBook { get; set; }

        public HardcoverReadingStatus? LastUpsertedStatus { get; private set; }

        public int? LastAudioProgressSeconds { get; private set; }

        public bool RecordedFinishDate { get; private set; }

        public Task<HardcoverUserIdentity?> GetMeAsync(HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<HardcoverUserIdentity?>(new HardcoverUserIdentity(42, "bryan"));

        public Task<IReadOnlyList<HardcoverSearchHit>> SearchBooksAsync(string query, int limit, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HardcoverSearchHit>>([]);

        public Task<HardcoverBook?> GetBookByIdAsync(int bookId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult(BookById);

        public Task<HardcoverBook?> GetBookByIsbnAsync(string isbn, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<HardcoverBook?>(null);

        public Task<IReadOnlyList<HardcoverAuthorSearchHit>> SearchAuthorsAsync(string query, int limit, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HardcoverAuthorSearchHit>>([]);

        public Task<HardcoverAuthor?> GetAuthorByIdAsync(int authorId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<HardcoverAuthor?>(null);

        public Task<HardcoverUserBook?> GetUserBookAsync(int hardcoverUserId, int bookId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult(ExistingUserBook);

        public Task<IReadOnlyList<HardcoverCompletedBook>> GetCompletedBooksAsync(int hardcoverUserId, HardcoverAuthCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HardcoverCompletedBook>>([]);

        public Task<HardcoverUserBook?> UpsertUserBookStatusAsync(int hardcoverUserId, int bookId, HardcoverReadingStatus status, HardcoverAuthCredentials credentials, CancellationToken cancellationToken)
        {
            LastUpsertedStatus = status;
            ExistingUserBook = new HardcoverUserBook(900, bookId, status, ExistingUserBook?.ActiveRead);
            return Task.FromResult<HardcoverUserBook?>(ExistingUserBook);
        }

        public Task<bool> UpdateAudioProgressAsync(HardcoverUserBook userBook, int progressSeconds, DateTimeOffset timestamp, HardcoverAuthCredentials credentials, CancellationToken cancellationToken)
        {
            LastAudioProgressSeconds = progressSeconds;
            return Task.FromResult(true);
        }

        public Task<bool> RecordCompletedReadAsync(HardcoverUserBook userBook, DateOnly finishedDate, HardcoverAuthCredentials credentials, CancellationToken cancellationToken)
        {
            RecordedFinishDate = true;
            return Task.FromResult(true);
        }
    }
}
