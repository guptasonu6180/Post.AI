using System.Security.Cryptography;
using System.Text;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Domain.Services;

namespace StoryPoster.Agent;

public static class AgentToolNames
{
    public const string PlanSeries = "plan_series";
    public const string WriteScripts = "write_scripts";
    public const string CreateVideos = "create_videos";
    public const string FillApprovalQueue = "fill_approval_queue";
    public const string ScheduleApproved = "schedule_approved";
    public const string CheckPublishingStatus = "check_publishing_status";
    public const string RetryFailures = "retry_failures";
    public const string ReadAnalytics = "read_analytics";

    public static readonly IReadOnlySet<string> AllowedTools = new HashSet<string>(StringComparer.Ordinal)
    {
        PlanSeries,
        WriteScripts,
        CreateVideos,
        FillApprovalQueue,
        ScheduleApproved,
        CheckPublishingStatus,
        RetryFailures,
        ReadAnalytics
    };
}

public sealed class KillSwitchGuard(IAgentRepository repository, IClock clock) : IKillSwitchGuard
{
    public async Task<bool> IsPausedAsync(CancellationToken cancellationToken = default)
    {
        var settings = await repository.GetSettingsAsync(cancellationToken);
        return settings.IsAutomationPaused;
    }

    public async Task SetPausedAsync(bool paused, string userId, CancellationToken cancellationToken = default)
    {
        var settings = await repository.GetSettingsAsync(cancellationToken);
        settings.IsAutomationPaused = paused;
        settings.PausedAtUtc = paused ? clock.UtcNow : null;
        settings.PausedByUserId = paused ? userId : null;
        settings.UpdatedAtUtc = clock.UtcNow;
        await repository.SaveSettingsAsync(settings, cancellationToken);
    }
}

public sealed class AiBudgetGuard(IAgentRepository repository, IClock clock) : IAiBudgetGuard
{
    public async Task<AiBudgetStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var settings = await repository.GetSettingsAsync(cancellationToken);
        var nowUtc = clock.UtcNow;

        // Compute day/month boundaries in Asia/Kolkata so caps match the owner's working day.
        var ist = ScheduleSlotCalculator.ResolveTimeZone(ScheduleSlotCalculator.DefaultTimeZoneId);
        var nowIst = TimeZoneInfo.ConvertTime(nowUtc, ist);
        var dayStartIst = new DateTime(nowIst.Year, nowIst.Month, nowIst.Day, 0, 0, 0, DateTimeKind.Unspecified);
        var monthStartIst = new DateTime(nowIst.Year, nowIst.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);

        var dayStartUtc = new DateTimeOffset(dayStartIst, ist.GetUtcOffset(dayStartIst)).ToUniversalTime();
        var dayEndUtc = dayStartUtc.AddDays(1);
        var monthStartUtc = new DateTimeOffset(monthStartIst, ist.GetUtcOffset(monthStartIst)).ToUniversalTime();
        var monthEndUtc = new DateTimeOffset(monthStartIst.AddMonths(1), ist.GetUtcOffset(monthStartIst.AddMonths(1))).ToUniversalTime();

        var todaySpend = await repository.GetSpendSumAsync(dayStartUtc, dayEndUtc, cancellationToken);
        var monthSpend = await repository.GetSpendSumAsync(monthStartUtc, monthEndUtc, cancellationToken);

        return new AiBudgetStatus(todaySpend, settings.DailyAiBudgetUsd, monthSpend, settings.MonthlyAiBudgetUsd);
    }

    public async Task<BudgetCheckResult> CanSpendAsync(
        decimal estimatedAdditionalUsd,
        CancellationToken cancellationToken = default)
    {
        if (estimatedAdditionalUsd < 0)
            estimatedAdditionalUsd = 0;

        var status = await GetStatusAsync(cancellationToken);

        if (status.TodaySpendUsd + estimatedAdditionalUsd > status.DailyLimitUsd)
        {
            return new BudgetCheckResult(
                false,
                $"Daily AI budget cap reached (${status.TodaySpendUsd:F4} spent / ${status.DailyLimitUsd:F2} limit).",
                status);
        }

        if (status.MonthSpendUsd + estimatedAdditionalUsd > status.MonthlyLimitUsd)
        {
            return new BudgetCheckResult(
                false,
                $"Monthly AI budget cap reached (${status.MonthSpendUsd:F4} spent / ${status.MonthlyLimitUsd:F2} limit).",
                status);
        }

        return new BudgetCheckResult(true, null, status);
    }

    public async Task RecordSpendAsync(
        AiSpendCategory category,
        string providerName,
        string modelName,
        int inputUnits,
        int outputUnits,
        decimal estimatedCostUsd,
        Guid? channelId = null,
        Guid? episodeId = null,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        await repository.AddSpendEntryAsync(new AiSpendLedger
        {
            Category = category,
            ProviderName = providerName,
            ModelName = modelName,
            InputUnits = inputUnits,
            OutputUnits = outputUnits,
            EstimatedCostUsd = estimatedCostUsd,
            ChannelId = channelId,
            EpisodeId = episodeId,
            AgentRunId = agentRunId,
            OccurredAtUtc = clock.UtcNow
        }, cancellationToken);

        await repository.SaveChangesAsync(cancellationToken);
    }
}

public static class ActionLinkTokenHelper
{
    public static (string RawToken, string TokenHash) CreateTokenPair()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var raw = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        return (raw, HashToken(raw));
    }

    public static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexStringLower(bytes);
    }
}
