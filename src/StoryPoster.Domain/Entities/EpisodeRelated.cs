using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Entities;

public class EpisodeScene
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public int SceneIndex { get; set; }
    public string NarrationSegment { get; set; } = string.Empty;
    public string ImagePrompt { get; set; } = string.Empty;
    public MotionPreset MotionPreset { get; set; } = MotionPreset.ZoomIn;
    public int StartMs { get; set; }
    public int DurationMs { get; set; }
    public Guid? ActiveImageAssetId { get; set; }
    public EpisodeAsset? ActiveImageAsset { get; set; }
}

public class EpisodeAsset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public Guid? SceneId { get; set; }
    public AssetType AssetType { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string? ModelName { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public DateTimeOffset? PublicUrlExpiresAtUtc { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string? Sha256Hash { get; set; }
    public int? DurationMs { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class EpisodeSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Publisher { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public DateTimeOffset RetrievedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? ExcerptNote { get; set; }
    public bool VerifiedByUser { get; set; }
}

public class EpisodeApproval
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public ApprovalAction Action { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string ReviewerUserId { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class MusicTrack
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string? Mood { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public int DurationMs { get; set; }
    public string LicenseType { get; set; } = string.Empty;
    public string? LicenseUrl { get; set; }
    public string? AttributionText { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
