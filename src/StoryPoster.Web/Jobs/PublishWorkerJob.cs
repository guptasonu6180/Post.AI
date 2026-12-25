using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;
using StoryPoster.Publishing.Abstractions;
using StoryPoster.Publishing.YouTube;

namespace StoryPoster.Web.Jobs;

public sealed class PublishWorkerJob(
    IDbContextFactory<StoryPosterDbContext> dbFactory,
    IEnumerable<ISocialPublisher> publishers,
    YouTubeOAuthService youTubeOAuth,
    ITokenProtector tokenProtector,
    IMediaStorage mediaStorage,
    IKillSwitchGuard killSwitch,
    INotificationService notifications,
    IClock clock,
    ILogger<PublishWorkerJob> logger)
{
    private readonly Dictionary<string, ISocialPublisher> _publishers =
        publishers.ToDictionary(p => p.PlatformKey, StringComparer.OrdinalIgnoreCase);

    public async Task ProcessDueTargetsAsync(CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return;

        await RecoverStaleTargetsAsync(cancellationToken);

        var now = clock.UtcNow;
        List<Guid> dueIds;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            dueIds = await db.PublishTargets
                .Where(t =>
                    (t.Status == PublishStatus.Pending || t.Status == PublishStatus.Processing) &&
                    (t.NextRetryUtc == null ? t.ScheduledUtc <= now : t.NextRetryUtc <= now))
                .OrderBy(t => t.ScheduledUtc)
                .Select(t => t.Id)
                .Take(10)
                .ToListAsync(cancellationToken);
        }

        foreach (var targetId in dueIds)
        {
            if (await killSwitch.IsPausedAsync(cancellationToken))
                break;

            await ProcessSingleTargetAsync(targetId, cancellationToken);
        }
    }

    public async Task<int> RecoverStaleTargetsAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var cutoff = now - PublishRecoveryPolicy.DefaultStaleThreshold;
        var recovered = 0;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var staleTargets = await db.PublishTargets
            .Include(t => t.Episode)
            .Include(t => t.SocialAccount)
            .Where(t =>
                (t.Status == PublishStatus.Claimed || t.Status == PublishStatus.Uploading) &&
                t.UpdatedAtUtc <= cutoff)
            .ToListAsync(cancellationToken);

        foreach (var target in staleTargets)
        {
            var action = PublishRecoveryPolicy.EvaluateStaleTarget(target, now);
            if (action == StaleRecoveryAction.None)
                continue;

            PublishRecoveryPolicy.ApplyRecovery(target, action, now);
            recovered++;

            if (action == StaleRecoveryAction.MarkNeedsManualCheck)
            {
                await notifications.NotifyAsync(
                    NotificationSeverity.Warning,
                    $"Stale upload requires manual check ({target.SocialAccount.Platform})",
                    $"'{target.Episode.CaptionTitle}' stayed in Uploading/Claimed too long. Verify on platform before retrying.",
                    nameof(PublishTarget),
                    target.Id,
                    cancellationToken);
            }
        }

        if (recovered > 0)
            await db.SaveChangesAsync(cancellationToken);

        return recovered;
    }

    private async Task ProcessSingleTargetAsync(Guid targetId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // Atomic claim prevents two concurrent Hangfire workers from uploading the same target twice!
        var claimed = await db.PublishTargets
            .Where(t => t.Id == targetId && (t.Status == PublishStatus.Pending || t.Status == PublishStatus.Processing))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, PublishStatus.Claimed)
                .SetProperty(t => t.UpdatedAtUtc, now),
                cancellationToken);

        if (claimed == 0)
            return;

        var target = await db.PublishTargets
            .Include(t => t.Episode)
                .ThenInclude(e => e.Assets)
            .Include(t => t.Episode)
                .ThenInclude(e => e.Sources)
            .Include(t => t.SocialAccount)
            .FirstOrDefaultAsync(t => t.Id == targetId, cancellationToken);

        if (target is null)
            return;

        var account = target.SocialAccount;
        var episode = target.Episode;
        var platformKey = account.Platform.ToString().ToLowerInvariant();

        // Defense-in-depth approval & content-hash check right before calling any social API.
        var guard = PublishGuard.Evaluate(episode, account, existingTarget: null);
        if (!guard.IsAllowed)
        {
            target.Status = PublishStatus.Cancelled;
            target.LastErrorCode = "guard_blocked";
            target.LastErrorMessage = guard.DenialReason;
            target.UpdatedAtUtc = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!_publishers.TryGetValue(platformKey, out var publisher))
        {
            target.Status = PublishStatus.Failed;
            target.LastErrorCode = "missing_publisher";
            target.LastErrorMessage = $"No ISocialPublisher plugin registered for '{platformKey}'.";
            target.UpdatedAtUtc = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        // Decrypt tokens (and refresh YouTube access token if expiring soon).
        string accessToken;
        string? refreshToken = null;
        try
        {
            accessToken = tokenProtector.Unprotect(account.EncryptedAccessToken);
            if (!string.IsNullOrEmpty(account.EncryptedRefreshToken))
                refreshToken = tokenProtector.Unprotect(account.EncryptedRefreshToken);
        }
        catch (Exception ex)
        {
            target.Status = PublishStatus.Failed;
            target.LastErrorMessage = $"Could not decrypt account tokens: {ex.Message}";
            target.UpdatedAtUtc = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (account.Platform == SocialPlatform.YouTube &&
            !string.IsNullOrEmpty(refreshToken) &&
            (!account.TokenExpiresAtUtc.HasValue || account.TokenExpiresAtUtc.Value <= now.AddMinutes(5)))
        {
            var refreshed = await youTubeOAuth.RefreshAccessTokenAsync(refreshToken, cancellationToken);
            if (!refreshed.Succeeded || string.IsNullOrEmpty(refreshed.AccessToken))
            {
                account.LastError = refreshed.ErrorMessage;
                account.UpdatedAtUtc = clock.UtcNow;
                target.Status = PublishStatus.Failed;
                target.LastErrorCode = "token_refresh_failed";
                target.LastErrorMessage = refreshed.ErrorMessage;
                target.UpdatedAtUtc = clock.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
                await notifications.NotifyAsync(NotificationSeverity.Error, "YouTube token refresh failed",
                    refreshed.ErrorMessage ?? "Reconnect your YouTube channel in /accounts.", nameof(SocialAccount), account.Id, cancellationToken);
                return;
            }

            accessToken = refreshed.AccessToken;
            account.EncryptedAccessToken = tokenProtector.Protect(accessToken);
            if (!string.IsNullOrEmpty(refreshed.RefreshToken))
                account.EncryptedRefreshToken = tokenProtector.Protect(refreshed.RefreshToken);
            account.TokenExpiresAtUtc = refreshed.ExpiresAtUtc;
            account.LastError = null;
            account.UpdatedAtUtc = clock.UtcNow;
        }

        var videoAsset = episode.Assets
            .Where(a => a.AssetType == AssetType.FinalVideo && a.IsActive)
            .OrderByDescending(a => a.Version)
            .FirstOrDefault();

        if (videoAsset is null)
        {
            target.Status = PublishStatus.Failed;
            target.LastErrorMessage = "No active FinalVideo asset found.";
            target.UpdatedAtUtc = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var localPath = mediaStorage.TryGetLocalPath(videoAsset.StorageKey);
        Uri? publicUrl = null;
        if (publisher.Capabilities.RequiresPublicVideoUrl)
        {
            var temp = await mediaStorage.GetTemporaryPublicUrlAsync(videoAsset.StorageKey, TimeSpan.FromMinutes(30), cancellationToken);
            publicUrl = temp?.Url;
        }

        string[] hashtags;
        try { hashtags = JsonSerializer.Deserialize<string[]>(episode.HashtagsJson) ?? []; }
        catch { hashtags = []; }

        target.AttemptCount++;
        target.Status = PublishStatus.Uploading;
        target.UpdatedAtUtc = clock.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var attempt = new PublishAttempt
        {
            PublishTargetId = target.Id,
            AttemptNumber = target.AttemptCount,
            StartedAtUtc = clock.UtcNow,
            Outcome = "InProgress"
        };
        db.PublishAttempts.Add(attempt);

        var request = new PublishRequest(
            target.Id,
            target.IdempotencyKey,
            episode.CaptionTitle,
            episode.CaptionDescription,
            hashtags,
            localPath,
            publicUrl,
            episode.IsAiGenerated,
            target.ScheduledUtc,
            target.ExternalContainerId,
            new SocialAccountCredentials(account.ExternalAccountId, accessToken, refreshToken, account.TokenExpiresAtUtc));

        PublishResult result;
        try
        {
            result = await publisher.PublishAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception while publishing target {TargetId} to {Platform}", target.Id, platformKey);
            // Upload may have reached the remote platform before throwing — NEVER blindly re-upload!
            result = new PublishResult(
                PublishOutcome.NeedsManualCheck,
                ExternalContainerId: target.ExternalContainerId,
                ErrorCode: "publisher_exception",
                ErrorMessage: $"Unexpected exception during upload: {ex.Message}. Check platform studio before retrying to avoid duplicate posts.");
        }

        attempt.CompletedAtUtc = clock.UtcNow;
        attempt.HttpStatusCode = result.HttpStatusCode;
        attempt.Outcome = result.Outcome.ToString();
        attempt.ResponseSummary = result.RawSummary;
        attempt.ErrorDetail = result.ErrorMessage;

        if (!string.IsNullOrEmpty(result.ExternalContainerId))
            target.ExternalContainerId = result.ExternalContainerId;

        target.LastErrorCode = result.ErrorCode;
        target.LastErrorMessage = result.ErrorMessage;
        target.UpdatedAtUtc = clock.UtcNow;

        switch (result.Outcome)
        {
            case PublishOutcome.Published:
                target.Status = PublishStatus.Published;
                target.ExternalPostId = result.ExternalPostId;
                target.ExternalPostUrl = result.ExternalPostUrl;
                target.AiLabelApplied = result.AiLabelApplied;
                target.PublishedAtUtc = clock.UtcNow;
                target.NextRetryUtc = null;
                logger.LogInformation("Published target {TargetId} to {Platform} postId={PostId}", target.Id, platformKey, result.ExternalPostId);
                await notifications.NotifyAsync(NotificationSeverity.Info, $"Published to {account.Platform}",
                    $"'{episode.CaptionTitle}' is live: {result.ExternalPostUrl}", nameof(PublishTarget), target.Id, cancellationToken);
                break;

            case PublishOutcome.Processing:
                target.Status = PublishStatus.Processing;
                target.NextRetryUtc = clock.UtcNow.AddMinutes(2);
                break;

            case PublishOutcome.NeedsManualCheck:
                target.Status = PublishStatus.NeedsManualCheck;
                target.NextRetryUtc = null;
                await notifications.NotifyAsync(NotificationSeverity.Warning, $"Manual check required ({account.Platform})",
                    result.ErrorMessage ?? "Upload outcome ambiguous — verify in platform studio before retrying.",
                    nameof(PublishTarget), target.Id, cancellationToken);
                break;

            case PublishOutcome.RetryableFailure when target.AttemptCount < target.MaxAttempts:
                target.Status = PublishStatus.Pending;
                var backoffMinutes = target.AttemptCount switch { 1 => 2, 2 => 10, _ => 30 };
                target.NextRetryUtc = clock.UtcNow.AddMinutes(backoffMinutes);
                break;

            default:
                target.Status = PublishStatus.Failed;
                target.NextRetryUtc = null;
                await notifications.NotifyAsync(NotificationSeverity.Error, $"Publish failed ({account.Platform})",
                    $"'{episode.CaptionTitle}': {result.ErrorMessage}", nameof(PublishTarget), target.Id, cancellationToken);
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
