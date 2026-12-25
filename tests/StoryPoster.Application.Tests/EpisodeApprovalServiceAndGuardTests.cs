using StoryPoster.Application.Abstractions;
using StoryPoster.Application.Services;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Application.Tests;

public class EpisodeApprovalServiceAndGuardTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeNotifications : INotificationService
    {
        public List<(NotificationSeverity Severity, string Title, string Message)> Items { get; } = [];

        public Task NotifyAsync(
            NotificationSeverity severity,
            string title,
            string message,
            string? relatedEntityType = null,
            Guid? relatedEntityId = null,
            CancellationToken cancellationToken = default)
        {
            Items.Add((severity, title, message));
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryRepo : IStoryPosterRepository
    {
        public List<Episode> Episodes { get; } = [];
        public List<SocialAccount> Accounts { get; } = [];
        public List<PublishTarget> Targets { get; } = [];

        public Task<Episode?> GetEpisodeWithDetailsAsync(Guid episodeId, CancellationToken ct = default) =>
            Task.FromResult(Episodes.FirstOrDefault(e => e.Id == episodeId));

        public Task<Series?> GetSeriesWithEpisodesAsync(Guid seriesId, CancellationToken ct = default) =>
            Task.FromResult(Episodes.Select(e => e.Series).FirstOrDefault(s => s.Id == seriesId));

        public Task<IReadOnlyList<SocialAccount>> GetEnabledSocialAccountsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SocialAccount>>(Accounts.Where(a => a.IsEnabled).ToList());

        public Task<PublishTarget?> GetPublishTargetAsync(Guid episodeId, Guid socialAccountId, CancellationToken ct = default) =>
            Task.FromResult(Targets.FirstOrDefault(t => t.EpisodeId == episodeId && t.SocialAccountId == socialAccountId));

        public Task AddPublishTargetAsync(PublishTarget target, CancellationToken ct = default)
        {
            Targets.Add(target);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static Episode BuildEpisode()
    {
        var series = new Series { Title = "Mahabharata", Topic = "Vidura Niti", ContentType = ContentType.Mythology };
        var ep = new Episode
        {
            SeriesId = series.Id,
            Series = series,
            PartNumber = 1,
            HookText = "Hook",
            StoryText = "Story",
            TeaserOrLessonText = "Lesson",
            CaptionTitle = "Title",
            CaptionDescription = "Desc",
            SourceNote = "BORI Critical Edition",
            TraditionType = TraditionType.CanonicalText,
            ScheduledUtc = new DateTimeOffset(2027, 1, 1, 4, 30, 0, TimeSpan.Zero),
            ApprovalStatus = EpisodeApprovalStatus.ReadyForReview
        };
        ep.Assets.Add(new EpisodeAsset
        {
            EpisodeId = ep.Id,
            AssetType = AssetType.FinalVideo,
            ProviderName = "FFmpeg",
            StorageKey = "final.mp4",
            ContentType = "video/mp4",
            Sha256Hash = "hash1",
            IsActive = true
        });
        return ep;
    }

    [Fact]
    public async Task ScheduleApprovedEpisode_IsIdempotentAcrossRepeatedCalls()
    {
        var repo = new InMemoryRepo();
        var notifications = new FakeNotifications();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
        var ep = BuildEpisode();
        repo.Episodes.Add(ep);
        repo.Accounts.Add(new SocialAccount { Platform = SocialPlatform.YouTube, DisplayName = "YT", ExternalAccountId = "ch1", IsEnabled = true });
        repo.Accounts.Add(new SocialAccount { Platform = SocialPlatform.Instagram, DisplayName = "IG", ExternalAccountId = "ig1", IsEnabled = true });

        var service = new EpisodeApprovalService(repo, clock, notifications);

        var approveResult = await service.ApproveAsync(ep.Id, "owner");
        Assert.True(approveResult.Succeeded);
        Assert.Single(notifications.Items);

        var firstSchedule = await service.ScheduleApprovedEpisodeAsync(ep.Id);
        var secondSchedule = await service.ScheduleApprovedEpisodeAsync(ep.Id);

        Assert.True(firstSchedule.Succeeded);
        Assert.True(secondSchedule.Succeeded);
        Assert.Equal(2, repo.Targets.Count); // Never duplicated
        Assert.Equal(EpisodeApprovalStatus.Scheduled, ep.ApprovalStatus);
    }

    [Fact]
    public void PublishGuard_BlocksUnapprovedPublishedAndAmbiguousTargets()
    {
        var ep = BuildEpisode();
        var account = new SocialAccount { Platform = SocialPlatform.YouTube, DisplayName = "YT", ExternalAccountId = "ch1", IsEnabled = true };

        // Unapproved
        Assert.False(PublishGuard.Evaluate(ep, account, null).IsAllowed);

        ep.Approve("owner", ContentType.Mythology, null, DateTimeOffset.UtcNow);
        Assert.True(PublishGuard.Evaluate(ep, account, null).IsAllowed);

        // Already published
        var published = new PublishTarget { Status = PublishStatus.Published };
        Assert.False(PublishGuard.Evaluate(ep, account, published).IsAllowed);

        // Ambiguous outcome
        var manualCheck = new PublishTarget { Status = PublishStatus.NeedsManualCheck };
        Assert.False(PublishGuard.Evaluate(ep, account, manualCheck).IsAllowed);

        // Disabled account
        account.IsEnabled = false;
        Assert.False(PublishGuard.Evaluate(ep, account, null).IsAllowed);
    }
}
