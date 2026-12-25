namespace StoryPoster.Publishing.Abstractions;

public static class PlatformKeys
{
    public const string YouTube = "youtube";
    public const string Instagram = "instagram";
    public const string Facebook = "facebook";
}

public sealed record PlatformCapabilities(
    bool SupportsDirectUpload,
    bool RequiresPublicVideoUrl,
    bool SupportsAiDisclosureFlag,
    bool SupportsScheduledPublish,
    int MaxTitleLength,
    int MaxCaptionLength,
    int DailyPublishLimit);

public sealed record SocialAccountCredentials(
    string ExternalAccountId,
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset? ExpiresAtUtc);

public sealed record PublishRequest(
    Guid PublishTargetId,
    string IdempotencyKey,
    string Title,
    string Description,
    IReadOnlyList<string> Hashtags,
    string? LocalVideoPath,
    Uri? PublicVideoUrl,
    bool IsAiGenerated,
    DateTimeOffset? ScheduledUtc,
    string? ExistingExternalContainerId,
    SocialAccountCredentials Credentials);

public enum PublishOutcome
{
    Published = 0,
    Processing = 1,
    RetryableFailure = 2,
    PermanentFailure = 3,
    NeedsManualCheck = 4
}

public sealed record PublishResult(
    PublishOutcome Outcome,
    string? ExternalContainerId = null,
    string? ExternalPostId = null,
    string? ExternalPostUrl = null,
    bool AiLabelApplied = false,
    int? HttpStatusCode = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? RawSummary = null);

public sealed record AccountHealthResult(
    bool IsHealthy,
    int? RemainingDailyQuota = null,
    string? ErrorMessage = null);

public interface ISocialPublisher
{
    string PlatformKey { get; }
    PlatformCapabilities Capabilities { get; }

    Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken cancellationToken = default);

    Task<AccountHealthResult> CheckHealthAsync(
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default);
}
