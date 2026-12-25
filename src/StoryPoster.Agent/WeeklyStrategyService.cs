using System.Text.Json;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Domain.Services;

namespace StoryPoster.Agent;

public interface IWeeklyRecommendationStore
{
    Task AddAsync(WeeklyRecommendation recommendation, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WeeklyRecommendation>> GetRecentAsync(int take = 10, CancellationToken cancellationToken = default);
    Task UpdateStatusAsync(Guid id, RecommendationStatus status, CancellationToken cancellationToken = default);
}

public sealed record WeeklyStrategyResult(
    bool Succeeded,
    WeeklyRecommendation? Recommendation = null,
    string? ErrorMessage = null);

public sealed class WeeklyStrategyService(
    IAgentRepository agentRepo,
    IWeeklyRecommendationStore recommendationStore,
    IAgentChatClientResolver clientResolver,
    IKillSwitchGuard killSwitch,
    IAiBudgetGuard budgetGuard,
    IClock clock)
{
    public async Task<WeeklyStrategyResult> GenerateWeeklyRecommendationsAsync(
        Guid? channelId = null,
        bool ignoreKillSwitch = false,
        CancellationToken cancellationToken = default)
    {
        if (!ignoreKillSwitch && await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, ErrorMessage: "Skipped because automation is paused.");

        var settings = await agentRepo.GetSettingsAsync(cancellationToken);
        var client = clientResolver.Resolve(settings.ActiveAgentProvider);

        var snapshots = await agentRepo.GetRecentAnalyticsAsync(50, cancellationToken);
        var series = await agentRepo.GetAllSeriesAsync(cancellationToken);

        var ist = ScheduleSlotCalculator.ResolveTimeZone(ScheduleSlotCalculator.DefaultTimeZoneId);
        var todayIst = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, ist).DateTime);
        var weekStart = todayIst.AddDays(-((7 + (todayIst.DayOfWeek - DayOfWeek.Monday)) % 7));

        string[] suggestedTopics;
        string[] suggestedTimes = ["10:00", "20:00"];
        string rationale;

        if (string.Equals(client.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase) || !client.IsConfigured)
        {
            suggestedTopics =
            [
                "Bhishma's Vow — Duty vs Personal Happiness (3 parts)",
                "Yudhishthira & the Yaksha Prashna — 5 Timeless Questions (4 parts)",
                "Abhimanyu's Courage — Preparing Before the Storm (3 parts)",
                "Draupadi's Question in the Kuru Court — Integrity & Justice (3 parts)"
            ];

            rationale = snapshots.Count == 0
                ? $"Generated baseline Mahabharata recommendations for week of {weekStart:yyyy-MM-dd} (existing series: {series.Count}). Connect YouTube/Meta analytics to unlock data-driven timing optimization."
                : $"Based on {snapshots.Count} analytics snapshots (total views: {snapshots.Sum(s => s.Views)}, likes: {snapshots.Sum(s => s.Likes)}), maintain 10:00 & 20:00 IST cadence with concise 45–55s moral hooks.";
        }
        else
        {
            var budget = await budgetGuard.CanSpendAsync(0.02m, cancellationToken);
            if (!budget.Allowed)
                return new(false, ErrorMessage: budget.Reason);

            var prompt =
                $"You are StoryPoster's weekly strategy advisor for an Indian creator posting short videos at 10:00 & 20:00 IST. " +
                $"Recent series count: {series.Count}. Analytics snapshots: {snapshots.Count}, total views: {snapshots.Sum(s => s.Views)}, likes: {snapshots.Sum(s => s.Likes)}. " +
                $"Suggest 4 respectful Mahabharata story series topics and recommend 2 optimal IST posting times (HH:mm). " +
                $"Return strict concise JSON: {{\"topics\":[\"...\"],\"postingTimes\":[\"10:00\",\"20:00\"],\"rationale\":\"...\"}}";

            var resp = await client.CompleteAsync(
                new AgentChatRequest(
                    "Respond only with valid JSON matching the requested schema. No invented statistics.",
                    [new AgentMessage(AgentMessageRole.User, prompt)],
                    [],
                    settings.ActiveAgentModel,
                    600),
                cancellationToken);

            await budgetGuard.RecordSpendAsync(
                AiSpendCategory.Agent,
                resp.ProviderName,
                resp.ModelName,
                resp.InputTokens,
                resp.OutputTokens,
                resp.EstimatedCostUsd,
                channelId,
                cancellationToken: cancellationToken);

            (suggestedTopics, suggestedTimes, rationale) = ParseStrategyJson(resp.Text);
        }

        var rec = new WeeklyRecommendation
        {
            ChannelId = channelId,
            WeekStartLocal = weekStart,
            SuggestedTopicsJson = JsonSerializer.Serialize(suggestedTopics),
            SuggestedPostingTimesJson = JsonSerializer.Serialize(suggestedTimes),
            Rationale = rationale,
            Status = RecommendationStatus.New,
            CreatedAtUtc = clock.UtcNow
        };

        await recommendationStore.AddAsync(rec, cancellationToken);
        return new(true, rec);
    }

    private static (string[] Topics, string[] Times, string Rationale) ParseStrategyJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return (["Vidura's Counsel on Calm Leadership"], ["10:00", "20:00"], "Default recommendation (empty model response).");

        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            try
            {
                using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
                var root = doc.RootElement;
                var topics = root.TryGetProperty("topics", out var t)
                    ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => !string.IsNullOrWhiteSpace(s)).ToArray()
                    : [];
                var times = root.TryGetProperty("postingTimes", out var pt)
                    ? pt.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => !string.IsNullOrWhiteSpace(s)).ToArray()
                    : ["10:00", "20:00"];
                var rationale = root.TryGetProperty("rationale", out var r) ? r.GetString() ?? "" : "Generated by AI Manager.";

                if (topics.Length > 0)
                    return (topics, times.Length > 0 ? times : ["10:00", "20:00"], rationale);
            }
            catch { }
        }

        return (["Dharma in Daily Choices — 3 Parts"], ["10:00", "20:00"], raw.Length > 3800 ? raw[..3800] : raw);
    }
}
