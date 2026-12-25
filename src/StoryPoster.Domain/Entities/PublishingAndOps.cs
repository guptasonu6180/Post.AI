using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Entities;

public class SocialAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public SocialPlatform Platform { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string ExternalAccountId { get; set; } = string.Empty;
    public string EncryptedAccessToken { get; set; } = string.Empty;
    public string? EncryptedRefreshToken { get; set; }
    public DateTimeOffset? TokenExpiresAtUtc { get; set; }
    public string? ScopesGranted { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? LastHealthCheckUtc { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<PublishTarget> PublishTargets { get; set; } = [];
}

public class PublishTarget
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public Guid SocialAccountId { get; set; }
    public SocialAccount SocialAccount { get; set; } = null!;

    public DateTimeOffset ScheduledUtc { get; set; }
    public PublishStatus Status { get; set; } = PublishStatus.Pending;

    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public DateTimeOffset? NextRetryUtc { get; set; }

    public string? ExternalContainerId { get; set; }
    public string? ExternalPostId { get; set; }
    public string? ExternalPostUrl { get; set; }
    public bool AiLabelApplied { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;
    public string? LastErrorCode { get; set; }
    public string? LastErrorMessage { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<PublishAttempt> Attempts { get; set; } = [];

    public static string BuildIdempotencyKey(Guid episodeId, Guid socialAccountId) =>
        $"{episodeId:N}:{socialAccountId:N}";
}

public class PublishAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PublishTargetId { get; set; }
    public PublishTarget PublishTarget { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public int? HttpStatusCode { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? ResponseSummary { get; set; }
    public string? ErrorDetail { get; set; }
}

public class GenerationJobLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? EpisodeId { get; set; }
    public Episode? Episode { get; set; }
    public GenerationStage Stage { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public decimal EstimatedCostUsd { get; set; }
    public int InputUnits { get; set; }
    public int OutputUnits { get; set; }
    public JobExecutionStatus Status { get; set; } = JobExecutionStatus.Queued;
    public string? ErrorDetail { get; set; }
    public string? HangfireJobId { get; set; }
    public int? DurationMs { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class AppNotification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public NotificationSeverity Severity { get; set; } = NotificationSeverity.Info;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? RelatedEntityType { get; set; }
    public Guid? RelatedEntityId { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset? SentEmailAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
