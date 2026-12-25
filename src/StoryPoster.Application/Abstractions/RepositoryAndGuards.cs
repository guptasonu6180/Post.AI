using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Application.Abstractions;

public interface IStoryPosterRepository
{
    Task<Episode?> GetEpisodeWithDetailsAsync(Guid episodeId, CancellationToken cancellationToken = default);
    Task<Series?> GetSeriesWithEpisodesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SocialAccount>> GetEnabledSocialAccountsAsync(CancellationToken cancellationToken = default);
    Task<PublishTarget?> GetPublishTargetAsync(Guid episodeId, Guid socialAccountId, CancellationToken cancellationToken = default);
    Task AddPublishTargetAsync(PublishTarget target, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public sealed record PublishGuardResult(bool IsAllowed, string? DenialReason);

public static class PublishGuard
{
    public static PublishGuardResult Evaluate(Episode episode, SocialAccount account, PublishTarget? existingTarget)
    {
        if (!account.IsEnabled)
            return new(false, $"Social account '{account.DisplayName}' is disabled.");

        if (existingTarget is not null && existingTarget.Status == PublishStatus.Published)
            return new(false, "This episode has already been published to this account.");

        if (existingTarget is not null && existingTarget.Status == PublishStatus.NeedsManualCheck)
            return new(false, "Previous upload outcome is ambiguous and requires manual check before retrying.");

        if (!episode.CanPublish(out var reason))
            return new(false, reason);

        return new(true, null);
    }
}

public sealed record DashboardSummary(
    int TotalSeries,
    int TotalEpisodes,
    int ReadyForReviewCount,
    int ApprovedCount,
    int ScheduledCount,
    int PublishedTargetsCount,
    int FailedTargetsCount,
    int ConnectedAccountsCount,
    int UnreadNotificationsCount);

public interface IDashboardQueries
{
    Task<DashboardSummary> GetSummaryAsync(CancellationToken cancellationToken = default);
}
