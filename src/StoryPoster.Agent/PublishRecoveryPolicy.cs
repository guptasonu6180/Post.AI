using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public enum StaleRecoveryAction
{
    None = 0,
    ResetToPending = 1,
    MarkNeedsManualCheck = 2
}

/// <summary>
/// Decides how to recover PublishTargets stuck in Claimed or Uploading (e.g., after a crash or hang).
/// Conservative by design: if an upload may have reached the platform, mark NeedsManualCheck and NEVER re-upload.
/// </summary>
public static class PublishRecoveryPolicy
{
    public static readonly TimeSpan DefaultStaleThreshold = TimeSpan.FromMinutes(10);

    public static StaleRecoveryAction EvaluateStaleTarget(
        PublishTarget target,
        DateTimeOffset nowUtc,
        TimeSpan? threshold = null)
    {
        var maxAge = threshold ?? DefaultStaleThreshold;
        if (target.Status is not (PublishStatus.Claimed or PublishStatus.Uploading))
            return StaleRecoveryAction.None;

        if (nowUtc - target.UpdatedAtUtc < maxAge)
            return StaleRecoveryAction.None;

        // If upload already started OR we already hold an external container/session ID,
        // the post may already exist remotely — never auto-retry!
        if (target.Status == PublishStatus.Uploading || !string.IsNullOrWhiteSpace(target.ExternalContainerId))
            return StaleRecoveryAction.MarkNeedsManualCheck;

        // Claimed without container ID and no upload started yet: safe to re-queue if attempts remain.
        return target.AttemptCount < target.MaxAttempts
            ? StaleRecoveryAction.ResetToPending
            : StaleRecoveryAction.MarkNeedsManualCheck;
    }

    public static PublishStatus ApplyRecovery(PublishTarget target, StaleRecoveryAction action, DateTimeOffset nowUtc)
    {
        if (action == StaleRecoveryAction.ResetToPending)
        {
            target.Status = PublishStatus.Pending;
            target.NextRetryUtc = nowUtc.AddMinutes(1);
            target.LastErrorCode = "stale_claimed_reset";
            target.LastErrorMessage = "Worker crashed while Claimed before upload started; safely reset to Pending.";
            target.UpdatedAtUtc = nowUtc;
        }
        else if (action == StaleRecoveryAction.MarkNeedsManualCheck)
        {
            target.Status = PublishStatus.NeedsManualCheck;
            target.NextRetryUtc = null;
            target.LastErrorCode = "stale_upload_manual_check";
            target.LastErrorMessage = "Target stayed stuck in Uploading/Claimed past timeout. Verify on platform before retrying to avoid duplicate posts.";
            target.UpdatedAtUtc = nowUtc;
        }

        return target.Status;
    }
}
