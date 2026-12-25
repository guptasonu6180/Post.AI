using System.Text.Json;
using StoryPoster.Application.Services;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public sealed class PlanSeriesToolHandler(SeriesPlanningService planningService) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.PlanSeries;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.PlanSeries,
        "Plan a new multi-part short video series (creates series and scheduled episode slots; optionally drafts scripts).",
        """{"type":"object","properties":{"topic":{"type":"string"},"contentType":{"type":"string","enum":["Mythology","Cricket","IndiaNews","GeneralStory"]},"languageCode":{"type":"string","enum":["en-IN","hi-IN"]},"partCount":{"type":"integer","minimum":1,"maximum":10},"sourceHint":{"type":"string"}},"required":["topic"]}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
        var root = doc.RootElement;

        var topic = root.TryGetProperty("topic", out var t) ? t.GetString() ?? "" : "";
        var contentTypeStr = root.TryGetProperty("contentType", out var ct) ? ct.GetString() : "Mythology";
        var contentType = Enum.TryParse<ContentType>(contentTypeStr, true, out var parsedCt) ? parsedCt : ContentType.Mythology;
        var lang = root.TryGetProperty("languageCode", out var l) ? l.GetString() ?? "en-IN" : "en-IN";
        var parts = root.TryGetProperty("partCount", out var p) && p.TryGetInt32(out var pv) ? Math.Clamp(pv, 1, 10) : 3;
        var sourceHint = root.TryGetProperty("sourceHint", out var sh) ? sh.GetString() : null;

        var startDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));
        var result = await planningService.CreateAndPlanSeriesAsync(
            new CreateSeriesCommand(topic, topic, contentType, lang, parts, startDate, [new TimeOnly(10, 0), new TimeOnly(20, 0)], SourceHint: sourceHint, GenerateScriptsImmediately: true),
            agentRunId,
            cancellationToken);

        if (!result.Succeeded)
            return new(false, JsonSerializer.Serialize(new { error = result.ErrorMessage }));

        return new(true, JsonSerializer.Serialize(new
        {
            seriesId = result.Series!.Id,
            title = result.Series.Title,
            partsCreated = result.Series.Episodes.Count,
            status = result.Series.Status.ToString()
        }));
    }
}

public sealed class WriteScriptsToolHandler(IAgentRepository repository, SeriesPlanningService planningService) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.WriteScripts;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.WriteScripts,
        "Generate or regenerate scripts for all draft episodes in a series.",
        """{"type":"object","properties":{"seriesId":{"type":"string"}},"required":["seriesId"]}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
        if (!doc.RootElement.TryGetProperty("seriesId", out var sidProp) || !Guid.TryParse(sidProp.GetString(), out var seriesId))
            return new(false, JsonSerializer.Serialize(new { error = "Valid seriesId is required." }));

        var series = await repository.GetSeriesWithDetailsAsync(seriesId, cancellationToken);
        if (series is null)
            return new(false, JsonSerializer.Serialize(new { error = "Series not found." }));

        var updated = 0;
        foreach (var ep in series.Episodes.Where(e => e.ApprovalStatus is EpisodeApprovalStatus.Draft or EpisodeApprovalStatus.NeedsRegen))
        {
            var res = await planningService.RegenerateEpisodeScriptAsync(seriesId, ep.Id, "ai-manager", agentRunId, cancellationToken);
            if (!res.Succeeded)
                return new(false, JsonSerializer.Serialize(new { updated, error = res.ErrorMessage }));
            updated++;
        }

        return new(true, JsonSerializer.Serialize(new { seriesId, scriptsWritten = updated }));
    }
}

public sealed class CreateVideosToolHandler(
    IAgentRepository repository,
    AssetGenerationService assetService,
    VideoRenderService renderService) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.CreateVideos;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.CreateVideos,
        "Generate voiceovers, vertical scene images, ASS captions, and 1080x1920 MP4 videos for scripted episodes.",
        """{"type":"object","properties":{"seriesId":{"type":"string"}}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        Guid? seriesId = null;
        if (!string.IsNullOrWhiteSpace(argumentsJson))
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.TryGetProperty("seriesId", out var sidProp) && Guid.TryParse(sidProp.GetString(), out var parsed))
                seriesId = parsed;
        }

        IReadOnlyList<Domain.Entities.Episode> targets;
        if (seriesId.HasValue)
        {
            var series = await repository.GetSeriesWithDetailsAsync(seriesId.Value, cancellationToken);
            targets = series?.Episodes.ToList() ?? [];
        }
        else
        {
            targets = await repository.GetEpisodesByStatusAsync(EpisodeApprovalStatus.ScriptGenerated, 10, cancellationToken);
        }

        var voices = 0;
        var images = 0;
        var videosRendered = 0;
        var totalCost = 0m;
        var errors = new List<string>();

        foreach (var ep in targets)
        {
            var res = await assetService.GenerateAllForEpisodeAsync(ep.Id, "ai-manager", agentRunId, cancellationToken);
            if (!res.Succeeded)
            {
                errors.Add($"Part {ep.PartNumber} assets: {res.ErrorMessage}");
                break;
            }
            voices += res.VoiceoversGenerated;
            images += res.ImagesGenerated;
            totalCost += res.TotalCostUsd;

            var vidRes = await renderService.RenderEpisodeVideoAsync(ep.Id, "ai-manager", cancellationToken);
            if (!vidRes.Succeeded)
            {
                errors.Add($"Part {ep.PartNumber} render: {vidRes.ErrorMessage}");
            }
            else
            {
                videosRendered++;
            }
        }

        return new(errors.Count == 0, JsonSerializer.Serialize(new
        {
            episodesProcessed = targets.Count,
            voiceoversGenerated = voices,
            imagesGenerated = images,
            videosRendered,
            totalCostUsd = totalCost,
            errors
        }));
    }
}

public sealed class FillApprovalQueueToolHandler(IAgentRepository repository) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.FillApprovalQueue;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.FillApprovalQueue,
        "Summarize episodes ready for human review (cannot approve them).",
        """{"type":"object","properties":{}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        var ready = await repository.GetEpisodesByStatusAsync(EpisodeApprovalStatus.ReadyForReview, 50, cancellationToken);
        var scripted = await repository.GetEpisodesByStatusAsync(EpisodeApprovalStatus.ScriptGenerated, 50, cancellationToken);

        return new(true, JsonSerializer.Serialize(new
        {
            readyForReviewCount = ready.Count,
            awaitingVideoRenderCount = scripted.Count,
            note = "Owner approval is always required before any episode can be scheduled or published."
        }));
    }
}

public sealed class ScheduleApprovedToolHandler(IAgentRepository repository, EpisodeApprovalService approvalService) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.ScheduleApproved;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.ScheduleApproved,
        "Schedule ONLY episodes already explicitly approved by the owner.",
        """{"type":"object","properties":{}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        var approved = await repository.GetEpisodesByStatusAsync(EpisodeApprovalStatus.Approved, 25, cancellationToken);
        var scheduled = 0;
        var errors = new List<string>();

        foreach (var ep in approved)
        {
            var res = await approvalService.ScheduleApprovedEpisodeAsync(ep.Id, cancellationToken);
            if (res.Succeeded) scheduled++;
            else if (res.ErrorMessage is not null) errors.Add($"{ep.CaptionTitle}: {res.ErrorMessage}");
        }

        return new(true, JsonSerializer.Serialize(new { checkedApproved = approved.Count, scheduled, notes = errors }));
    }
}

public sealed class CheckPublishingStatusToolHandler(IAgentRepository repository) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.CheckPublishingStatus;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.CheckPublishingStatus,
        "Check publishing target counts grouped by status (Pending, Published, Failed, NeedsManualCheck).",
        """{"type":"object","properties":{}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        var targets = await repository.GetPublishTargetsAsync(null, 200, cancellationToken);
        var grouped = targets
            .GroupBy(t => t.Status.ToString())
            .ToDictionary(g => g.Key, g => g.Count());

        return new(true, JsonSerializer.Serialize(new { total = targets.Count, byStatus = grouped }));
    }
}

public sealed class RetryFailuresToolHandler(IAgentRepository repository) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.RetryFailures;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.RetryFailures,
        "Queue retry for safely retryable failed publish targets. Never retries ambiguous NeedsManualCheck targets.",
        """{"type":"object","properties":{}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        var failed = await repository.GetPublishTargetsAsync(PublishStatus.Failed, 25, cancellationToken);
        var retried = 0;

        foreach (var target in failed.Where(t => t.AttemptCount < t.MaxAttempts))
        {
            target.Status = PublishStatus.Pending;
            target.NextRetryUtc = DateTimeOffset.UtcNow;
            retried++;
        }

        if (retried > 0)
            await repository.SaveChangesAsync(cancellationToken);

        return new(true, JsonSerializer.Serialize(new
        {
            failedFound = failed.Count,
            requeuedForRetry = retried,
            manualCheckSkipped = "NeedsManualCheck targets are never retried automatically to avoid duplicate posts."
        }));
    }
}

public sealed class ReadAnalyticsToolHandler(IAgentRepository repository) : IAgentToolHandler
{
    public string ToolName => AgentToolNames.ReadAnalytics;

    public AgentToolDefinition Definition { get; } = new(
        AgentToolNames.ReadAnalytics,
        "Read recent video analytics snapshots (views, likes, comments, shares, watch time).",
        """{"type":"object","properties":{}}""");

    public async Task<AgentToolExecutionResult> ExecuteAsync(Guid agentRunId, string argumentsJson, CancellationToken cancellationToken = default)
    {
        var snapshots = await repository.GetRecentAnalyticsAsync(25, cancellationToken);
        return new(true, JsonSerializer.Serialize(new
        {
            snapshotCount = snapshots.Count,
            totalViews = snapshots.Sum(s => s.Views),
            totalLikes = snapshots.Sum(s => s.Likes),
            note = snapshots.Count == 0
                ? "Analytics populate after live publishing plugins are connected in Phases 6–7."
                : "Recent snapshots returned."
        }));
    }
}
