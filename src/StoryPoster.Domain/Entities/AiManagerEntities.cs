using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Entities;

public class Channel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string DefaultLanguageCode { get; set; } = "en-IN";
    public string DefaultTimeZoneId { get; set; } = "Asia/Kolkata";
    public string DefaultPostingTimesJson { get; set; } = "[\"10:00\",\"20:00\"]";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<Series> Series { get; set; } = [];
    public ICollection<SocialAccount> SocialAccounts { get; set; } = [];
    public ICollection<WeeklyRecommendation> WeeklyRecommendations { get; set; } = [];
}

public class LanguageProfile
{
    public string Code { get; set; } = "en-IN";
    public string DisplayName { get; set; } = "English (India)";
    public string? DefaultVoiceId { get; set; }
    public string CaptionFontFamily { get; set; } = "Noto Sans";
    public bool IsRtl { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public class AutomationSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public bool IsAutomationPaused { get; set; }
    public DateTimeOffset? PausedAtUtc { get; set; }
    public string? PausedByUserId { get; set; }

    public decimal DailyAiBudgetUsd { get; set; } = 2.00m;
    public decimal MonthlyAiBudgetUsd { get; set; } = 25.00m;

    public string ActiveAgentProvider { get; set; } = "Mock";
    public string ActiveAgentModel { get; set; } = "mock-manager-v1";
    public string ActiveScriptProvider { get; set; } = "Mock";
    public string ActiveScriptModel { get; set; } = "mock-script-v1";
    public string ActiveVoiceProvider { get; set; } = "Mock";
    public string ActiveImageProvider { get; set; } = "Mock";
    public string DefaultEnglishVoiceId { get; set; } = "en-IN-PrabhatNeural";
    public string DefaultHindiVoiceId { get; set; } = "hi-IN-MadhurNeural";
    public int MaxToolCallsPerRun { get; set; } = 12;

    public string DailyDigestTimeLocal { get; set; } = "21:00";
    public DigestChannel DigestChannel { get; set; } = DigestChannel.Email;

    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class AiSpendLedger
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChannelId { get; set; }
    public Guid? EpisodeId { get; set; }
    public Guid? AgentRunId { get; set; }
    public AiSpendCategory Category { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public int InputUnits { get; set; }
    public int OutputUnits { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class AgentRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AgentRunTrigger Trigger { get; set; } = AgentRunTrigger.Manual;
    public Guid? ChannelId { get; set; }
    public string GoalPrompt { get; set; } = string.Empty;
    public string ProviderName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public AgentRunStatus Status { get; set; } = AgentRunStatus.Running;
    public string? Summary { get; set; }
    public string? ErrorMessage { get; set; }
    public decimal TotalCostUsd { get; set; }
    public int ToolCallCount { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }

    public ICollection<AgentActionLog> Actions { get; set; } = [];
}

public class AgentActionLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AgentRunId { get; set; }
    public AgentRun AgentRun { get; set; } = null!;
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public AgentActionOutcome Outcome { get; set; }
    public string? BlockedReason { get; set; }
    public string? ResultSummaryJson { get; set; }
    public int DurationMs { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class VideoAnalyticsSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PublishTargetId { get; set; }
    public PublishTarget PublishTarget { get; set; } = null!;
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public long Views { get; set; }
    public long Likes { get; set; }
    public long Comments { get; set; }
    public long Shares { get; set; }
    public double WatchTimeSeconds { get; set; }
    public double AverageViewPercentage { get; set; }
}

public class WeeklyRecommendation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public DateOnly WeekStartLocal { get; set; }
    public string SuggestedTopicsJson { get; set; } = "[]";
    public string SuggestedPostingTimesJson { get; set; } = "[]";
    public string Rationale { get; set; } = string.Empty;
    public RecommendationStatus Status { get; set; } = RecommendationStatus.New;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class ActionLinkToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = string.Empty;
    public Guid EpisodeId { get; set; }
    public Episode Episode { get; set; } = null!;
    public ActionLinkIntent IntendedAction { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsUsable(DateTimeOffset utcNow) =>
        UsedAtUtc is null && ExpiresAtUtc > utcNow;
}
