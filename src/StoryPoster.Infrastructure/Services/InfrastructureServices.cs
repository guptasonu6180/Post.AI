using Microsoft.EntityFrameworkCore;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Infrastructure.Services;

public sealed class DatabaseNotificationService(StoryPosterDbContext dbContext, IClock clock)
    : INotificationService
{
    public async Task NotifyAsync(
        NotificationSeverity severity,
        string title,
        string message,
        string? relatedEntityType = null,
        Guid? relatedEntityId = null,
        CancellationToken cancellationToken = default)
    {
        dbContext.AppNotifications.Add(new AppNotification
        {
            Severity = severity,
            Title = title,
            Message = message,
            RelatedEntityType = relatedEntityType,
            RelatedEntityId = relatedEntityId,
            CreatedAtUtc = clock.UtcNow
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

public sealed class StoryPosterRepository(StoryPosterDbContext dbContext) : IStoryPosterRepository
{
    public Task<Episode?> GetEpisodeWithDetailsAsync(Guid episodeId, CancellationToken cancellationToken = default) =>
        dbContext.Episodes
            .Include(e => e.Series)
            .Include(e => e.MusicTrack)
            .Include(e => e.Scenes)
            .Include(e => e.Assets)
            .Include(e => e.Sources)
            .Include(e => e.Approvals)
            .Include(e => e.PublishTargets)
            .FirstOrDefaultAsync(e => e.Id == episodeId, cancellationToken);

    public Task<Series?> GetSeriesWithEpisodesAsync(Guid seriesId, CancellationToken cancellationToken = default) =>
        dbContext.Series
            .Include(s => s.Episodes.OrderBy(e => e.PartNumber))
            .FirstOrDefaultAsync(s => s.Id == seriesId, cancellationToken);

    public async Task<IReadOnlyList<SocialAccount>> GetEnabledSocialAccountsAsync(CancellationToken cancellationToken = default) =>
        await dbContext.SocialAccounts
            .Where(a => a.IsEnabled)
            .OrderBy(a => a.Platform)
            .ThenBy(a => a.DisplayName)
            .ToListAsync(cancellationToken);

    public Task<PublishTarget?> GetPublishTargetAsync(
        Guid episodeId,
        Guid socialAccountId,
        CancellationToken cancellationToken = default) =>
        dbContext.PublishTargets
            .FirstOrDefaultAsync(t => t.EpisodeId == episodeId && t.SocialAccountId == socialAccountId, cancellationToken);

    public async Task AddPublishTargetAsync(PublishTarget target, CancellationToken cancellationToken = default) =>
        await dbContext.PublishTargets.AddAsync(target, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

public sealed class DashboardQueries(IDbContextFactory<StoryPosterDbContext> dbContextFactory) : IDashboardQueries
{
    public async Task<DashboardSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var totalSeries = await dbContext.Series.CountAsync(cancellationToken);
        var totalEpisodes = await dbContext.Episodes.CountAsync(cancellationToken);
        var readyForReview = await dbContext.Episodes.CountAsync(e => e.ApprovalStatus == EpisodeApprovalStatus.ReadyForReview, cancellationToken);
        var approved = await dbContext.Episodes.CountAsync(e => e.ApprovalStatus == EpisodeApprovalStatus.Approved, cancellationToken);
        var scheduled = await dbContext.Episodes.CountAsync(e => e.ApprovalStatus == EpisodeApprovalStatus.Scheduled, cancellationToken);
        var published = await dbContext.PublishTargets.CountAsync(t => t.Status == PublishStatus.Published, cancellationToken);
        var failed = await dbContext.PublishTargets.CountAsync(t => t.Status == PublishStatus.Failed || t.Status == PublishStatus.NeedsManualCheck, cancellationToken);
        var accounts = await dbContext.SocialAccounts.CountAsync(a => a.IsEnabled, cancellationToken);
        var unreadAlerts = await dbContext.AppNotifications.CountAsync(n => !n.IsRead, cancellationToken);

        return new DashboardSummary(
            totalSeries,
            totalEpisodes,
            readyForReview,
            approved,
            scheduled,
            published,
            failed,
            accounts,
            unreadAlerts);
    }
}
