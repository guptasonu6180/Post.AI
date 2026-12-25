using StoryPoster.Domain.Enums;
using StoryPoster.Domain.Services;

namespace StoryPoster.Domain.Entities;

public class Episode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SeriesId { get; set; }
    public Series Series { get; set; } = null!;
    public int PartNumber { get; set; }
    public int DurationTargetSec { get; set; } = 55;

    public string HookText { get; set; } = string.Empty;
    public string StoryText { get; set; } = string.Empty;
    public string TeaserOrLessonText { get; set; } = string.Empty;
    public string FullNarrationText { get; set; } = string.Empty;

    public string CaptionTitle { get; set; } = string.Empty;
    public string CaptionDescription { get; set; } = string.Empty;
    public string HashtagsJson { get; set; } = "[]";

    public string? SourceNote { get; set; }
    public TraditionType TraditionType { get; set; } = TraditionType.NotApplicable;
    public bool IsAiGenerated { get; set; } = true;

    public Guid? MusicTrackId { get; set; }
    public MusicTrack? MusicTrack { get; set; }

    public DateTime ScheduledLocalDateTime { get; set; }
    public DateTimeOffset ScheduledUtc { get; set; }

    public EpisodeApprovalStatus ApprovalStatus { get; set; } = EpisodeApprovalStatus.Draft;
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? ApprovedByUserId { get; set; }
    public string? ApprovedContentHash { get; set; }

    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<EpisodeScene> Scenes { get; set; } = [];
    public ICollection<EpisodeAsset> Assets { get; set; } = [];
    public ICollection<EpisodeSource> Sources { get; set; } = [];
    public ICollection<EpisodeApproval> Approvals { get; set; } = [];
    public ICollection<PublishTarget> PublishTargets { get; set; } = [];
    public ICollection<GenerationJobLog> JobLogs { get; set; } = [];

    public string ComputeContentHash() => ContentHashCalculator.ComputeEpisodeHash(this);

    public bool HasActiveFinalVideo() =>
        Assets.Any(a => a.AssetType == AssetType.FinalVideo && a.IsActive);

    public bool CanApprove(ContentType contentType, out string? reason)
    {
        if (ApprovalStatus is not (EpisodeApprovalStatus.ReadyForReview or EpisodeApprovalStatus.Rejected))
        {
            reason = $"Episode cannot be approved from status '{ApprovalStatus}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(HookText) || string.IsNullOrWhiteSpace(StoryText))
        {
            reason = "Script hook and story body are required before approval.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(CaptionTitle))
        {
            reason = "A title is required before approval.";
            return false;
        }

        if (!HasActiveFinalVideo())
        {
            reason = "A rendered final video is required before approval.";
            return false;
        }

        if (contentType == ContentType.Mythology &&
            (string.IsNullOrWhiteSpace(SourceNote) || TraditionType == TraditionType.NotApplicable))
        {
            reason = "Mythology episodes require a source note and tradition classification.";
            return false;
        }

        if (contentType is ContentType.Cricket or ContentType.IndiaNews)
        {
            if (Sources.Count == 0 || !Sources.All(s => s.VerifiedByUser))
            {
                reason = "Cricket and India News episodes require verified source links before approval.";
                return false;
            }
        }

        reason = null;
        return true;
    }

    public void Approve(string userId, ContentType contentType, string? notes, DateTimeOffset utcNow)
    {
        if (!CanApprove(contentType, out var reason))
            throw new InvalidOperationException(reason);

        var hash = ComputeContentHash();
        ApprovalStatus = EpisodeApprovalStatus.Approved;
        ApprovedByUserId = userId;
        ApprovedAtUtc = utcNow;
        ApprovedContentHash = hash;
        UpdatedAtUtc = utcNow;

        Approvals.Add(new EpisodeApproval
        {
            EpisodeId = Id,
            Action = ApprovalAction.Approved,
            ContentHash = hash,
            ReviewerUserId = userId,
            Notes = notes,
            CreatedAtUtc = utcNow
        });
    }

    public void Reject(string userId, string? notes, DateTimeOffset utcNow)
    {
        var hash = ComputeContentHash();
        ApprovalStatus = EpisodeApprovalStatus.Rejected;
        ApprovedByUserId = null;
        ApprovedAtUtc = null;
        ApprovedContentHash = null;
        UpdatedAtUtc = utcNow;

        Approvals.Add(new EpisodeApproval
        {
            EpisodeId = Id,
            Action = ApprovalAction.Rejected,
            ContentHash = hash,
            ReviewerUserId = userId,
            Notes = notes,
            CreatedAtUtc = utcNow
        });
    }

    public void RequestRegeneration(string userId, string? notes, DateTimeOffset utcNow)
    {
        var hash = ComputeContentHash();
        ApprovalStatus = EpisodeApprovalStatus.NeedsRegen;
        ApprovedByUserId = null;
        ApprovedAtUtc = null;
        ApprovedContentHash = null;
        UpdatedAtUtc = utcNow;

        Approvals.Add(new EpisodeApproval
        {
            EpisodeId = Id,
            Action = ApprovalAction.RegenRequested,
            ContentHash = hash,
            ReviewerUserId = userId,
            Notes = notes,
            CreatedAtUtc = utcNow
        });
    }

    public bool RevokeApprovalIfModified(string userId, DateTimeOffset utcNow, string? reason = null)
    {
        if (ApprovalStatus is not (EpisodeApprovalStatus.Approved or EpisodeApprovalStatus.Scheduled))
            return false;

        var currentHash = ComputeContentHash();
        if (string.Equals(currentHash, ApprovedContentHash, StringComparison.Ordinal))
            return false;

        ApprovalStatus = EpisodeApprovalStatus.ReadyForReview;
        ApprovedByUserId = null;
        ApprovedAtUtc = null;
        ApprovedContentHash = null;
        UpdatedAtUtc = utcNow;

        Approvals.Add(new EpisodeApproval
        {
            EpisodeId = Id,
            Action = ApprovalAction.RevokedByEdit,
            ContentHash = currentHash,
            ReviewerUserId = userId,
            Notes = reason ?? "Approval automatically revoked because episode content changed.",
            CreatedAtUtc = utcNow
        });

        return true;
    }

    public bool CanPublish(out string? reason)
    {
        if (ApprovalStatus is not (EpisodeApprovalStatus.Approved or EpisodeApprovalStatus.Scheduled))
        {
            reason = $"Episode is not approved for publishing (status: {ApprovalStatus}).";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ApprovedContentHash))
        {
            reason = "Approved content hash is missing.";
            return false;
        }

        var currentHash = ComputeContentHash();
        if (!string.Equals(currentHash, ApprovedContentHash, StringComparison.Ordinal))
        {
            reason = "Episode content has changed since approval.";
            return false;
        }

        if (!HasActiveFinalVideo())
        {
            reason = "No active final video asset found.";
            return false;
        }

        reason = null;
        return true;
    }

    public void MarkScheduled(DateTimeOffset utcNow)
    {
        if (!CanPublish(out var reason))
            throw new InvalidOperationException(reason);

        ApprovalStatus = EpisodeApprovalStatus.Scheduled;
        UpdatedAtUtc = utcNow;
    }

    public void RebuildFullNarration()
    {
        FullNarrationText = string.Join(" ",
            new[] { HookText, StoryText, TeaserOrLessonText }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim()));
    }
}
