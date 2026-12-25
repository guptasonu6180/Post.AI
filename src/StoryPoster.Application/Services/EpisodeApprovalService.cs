using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Application.Services;

public sealed record ApprovalDecisionResult(bool Succeeded, string? ErrorMessage);

public sealed class EpisodeApprovalService(
    IStoryPosterRepository repository,
    IClock clock,
    INotificationService notifications)
{
    public async Task<ApprovalDecisionResult> ApproveAsync(
        Guid episodeId,
        string userId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var episode = await repository.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, "Episode not found.");

        if (!episode.CanApprove(episode.Series.ContentType, out var reason))
            return new(false, reason);

        episode.Approve(userId, episode.Series.ContentType, notes, clock.UtcNow);
        await repository.SaveChangesAsync(cancellationToken);

        await notifications.NotifyAsync(
            NotificationSeverity.Info,
            "Episode approved",
            $"'{episode.CaptionTitle}' (Part {episode.PartNumber}) is approved and ready to schedule.",
            nameof(Episode),
            episode.Id,
            cancellationToken);

        return new(true, null);
    }

    public async Task<ApprovalDecisionResult> RejectAsync(
        Guid episodeId,
        string userId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var episode = await repository.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, "Episode not found.");

        episode.Reject(userId, notes, clock.UtcNow);
        await repository.SaveChangesAsync(cancellationToken);
        return new(true, null);
    }

    public async Task<ApprovalDecisionResult> ScheduleApprovedEpisodeAsync(
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var episode = await repository.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, "Episode not found.");

        if (!episode.CanPublish(out var reason))
            return new(false, reason);

        var accounts = await repository.GetEnabledSocialAccountsAsync(cancellationToken);
        if (accounts.Count == 0)
            return new(false, "No enabled social accounts connected yet.");

        foreach (var account in accounts)
        {
            var existing = await repository.GetPublishTargetAsync(episode.Id, account.Id, cancellationToken);
            if (existing is not null)
                continue;

            var target = new PublishTarget
            {
                EpisodeId = episode.Id,
                SocialAccountId = account.Id,
                ScheduledUtc = episode.ScheduledUtc,
                Status = PublishStatus.Pending,
                IdempotencyKey = PublishTarget.BuildIdempotencyKey(episode.Id, account.Id),
                CreatedAtUtc = clock.UtcNow,
                UpdatedAtUtc = clock.UtcNow
            };
            await repository.AddPublishTargetAsync(target, cancellationToken);
        }

        episode.MarkScheduled(clock.UtcNow);
        await repository.SaveChangesAsync(cancellationToken);
        return new(true, null);
    }
}
