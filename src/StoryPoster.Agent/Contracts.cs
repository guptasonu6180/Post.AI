using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public sealed record AgentToolDefinition(
    string Name,
    string Description,
    string ParametersJsonSchema);

public enum AgentMessageRole
{
    User = 0,
    Assistant = 1,
    Tool = 2
}

public sealed record AgentToolCall(
    string Id,
    string Name,
    string ArgumentsJson);

public sealed record AgentMessage(
    AgentMessageRole Role,
    string? Content = null,
    IReadOnlyList<AgentToolCall>? ToolCalls = null,
    string? ToolCallId = null,
    string? ToolName = null);

public sealed record AgentChatRequest(
    string SystemPrompt,
    IReadOnlyList<AgentMessage> Messages,
    IReadOnlyList<AgentToolDefinition> Tools,
    string? ModelOverride = null,
    int MaxOutputTokens = 1600);

public sealed record AgentChatResponse(
    string ProviderName,
    string ModelName,
    string? Text,
    IReadOnlyList<AgentToolCall> ToolCalls,
    int InputTokens,
    int OutputTokens,
    decimal EstimatedCostUsd,
    string? StopReason = null);

public interface IAgentChatClient
{
    string ProviderName { get; }
    bool IsConfigured { get; }
    string DefaultModel { get; }

    Task<AgentChatResponse> CompleteAsync(
        AgentChatRequest request,
        CancellationToken cancellationToken = default);
}

public interface IAgentChatClientResolver
{
    IAgentChatClient Resolve(string providerName);
    IReadOnlyList<(string ProviderName, bool IsConfigured, string DefaultModel)> ListProviders();
}

public sealed record AgentToolExecutionResult(
    bool Succeeded,
    string ResultSummaryJson,
    bool Blocked = false,
    string? BlockedReason = null);

public interface IAgentToolHandler
{
    string ToolName { get; }
    AgentToolDefinition Definition { get; }

    Task<AgentToolExecutionResult> ExecuteAsync(
        Guid agentRunId,
        string argumentsJson,
        CancellationToken cancellationToken = default);
}

public sealed record AiBudgetStatus(
    decimal TodaySpendUsd,
    decimal DailyLimitUsd,
    decimal MonthSpendUsd,
    decimal MonthlyLimitUsd)
{
    public decimal RemainingDailyUsd => Math.Max(0, DailyLimitUsd - TodaySpendUsd);
    public decimal RemainingMonthlyUsd => Math.Max(0, MonthlyLimitUsd - MonthSpendUsd);
}

public sealed record BudgetCheckResult(bool Allowed, string? Reason, AiBudgetStatus Status);

public interface IAiBudgetGuard
{
    Task<AiBudgetStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<BudgetCheckResult> CanSpendAsync(
        decimal estimatedAdditionalUsd,
        CancellationToken cancellationToken = default);

    Task RecordSpendAsync(
        AiSpendCategory category,
        string providerName,
        string modelName,
        int inputUnits,
        int outputUnits,
        decimal estimatedCostUsd,
        Guid? channelId = null,
        Guid? episodeId = null,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default);
}

public interface IKillSwitchGuard
{
    Task<bool> IsPausedAsync(CancellationToken cancellationToken = default);
    Task SetPausedAsync(bool paused, string userId, CancellationToken cancellationToken = default);
}

public interface IAgentRepository
{
    Task<AutomationSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task SaveSettingsAsync(AutomationSettings settings, CancellationToken cancellationToken = default);
    Task<decimal> GetSpendSumAsync(DateTimeOffset fromUtcInclusive, DateTimeOffset toUtcExclusive, CancellationToken cancellationToken = default);
    Task AddSpendEntryAsync(AiSpendLedger entry, CancellationToken cancellationToken = default);
    Task AddAgentRunAsync(AgentRun run, CancellationToken cancellationToken = default);
    Task AddAgentActionLogAsync(AgentActionLog log, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid agentRunId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default);
    Task<Series?> GetSeriesWithDetailsAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task AddSeriesAsync(Series series, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(EpisodeApprovalStatus status, int take = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(PublishStatus? status = null, int take = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(int take = 50, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
