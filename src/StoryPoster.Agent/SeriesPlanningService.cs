using System.Diagnostics;
using System.Text.Json;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Domain.Services;

namespace StoryPoster.Agent;

public sealed record CreateSeriesCommand(
    string Topic,
    string? Title,
    ContentType ContentType,
    string LanguageCode,
    int PartCount,
    DateOnly StartDateLocal,
    IReadOnlyList<TimeOnly> PostingTimesLocal,
    string TimeZoneId = ScheduleSlotCalculator.DefaultTimeZoneId,
    string? SourceHint = null,
    bool GenerateScriptsImmediately = true,
    Guid? ChannelId = null);

public sealed record SeriesCreationResult(
    bool Succeeded,
    Series? Series,
    string? ErrorMessage);

public sealed class SeriesPlanningService(
    IAgentRepository repository,
    IScriptGeneratorResolver scriptResolver,
    IKillSwitchGuard killSwitch,
    IAiBudgetGuard budgetGuard,
    IClock clock)
{
    private const decimal EstimatedCostPerPlanUsd = 0.005m;
    private const decimal EstimatedCostPerScriptUsd = 0.008m;

    public async Task<SeriesCreationResult> CreateAndPlanSeriesAsync(
        CreateSeriesCommand command,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.Topic))
            return new(false, null, "Topic is required.");

        if (command.PartCount is < 1 or > 20)
            return new(false, null, "Part count must be between 1 and 20.");

        if (command.PostingTimesLocal.Count == 0)
            return new(false, null, "At least one posting time is required.");

        if (await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, null, "Automation is currently paused. Resume automation to plan a series.");

        var settings = await repository.GetSettingsAsync(cancellationToken);
        IScriptGenerator scriptGenerator;
        try
        {
            scriptGenerator = scriptResolver.Resolve(settings.ActiveScriptProvider);
        }
        catch (InvalidOperationException ex)
        {
            return new(false, null, ex.Message);
        }

        // Cricket & India News scripts can ONLY be drafted after source links are attached & verified!
        var generateNow = command.GenerateScriptsImmediately &&
                          command.ContentType is not (ContentType.Cricket or ContentType.IndiaNews);

        var projected = EstimatedCostPerPlanUsd +
            (generateNow ? command.PartCount * EstimatedCostPerScriptUsd : 0m);

        if (!string.Equals(scriptGenerator.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            var budgetCheck = await budgetGuard.CanSpendAsync(projected, cancellationToken);
            if (!budgetCheck.Allowed)
                return new(false, null, budgetCheck.Reason);
        }

        var language = command.LanguageCode.StartsWith("hi", StringComparison.OrdinalIgnoreCase)
            ? ContentLanguage.Hindi
            : ContentLanguage.English;

        var slots = ScheduleSlotCalculator.GenerateSlots(
            command.StartDateLocal,
            command.PostingTimesLocal,
            command.PartCount,
            command.TimeZoneId);

        IReadOnlyList<PlannedPart> plannedParts;
        try
        {
            plannedParts = await scriptGenerator.PlanSeriesAsync(
                new ScriptPlanRequest(command.Topic.Trim(), command.ContentType, language, command.PartCount, command.SourceHint),
                cancellationToken);
        }
        catch (Exception ex)
        {
            return new(false, null, $"Series planning failed ({scriptGenerator.ProviderName}): {ex.Message}");
        }

        if (!string.Equals(scriptGenerator.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            await budgetGuard.RecordSpendAsync(
                AiSpendCategory.Script,
                scriptGenerator.ProviderName,
                settings.ActiveScriptModel,
                250,
                400,
                EstimatedCostPerPlanUsd,
                command.ChannelId,
                null,
                agentRunId,
                cancellationToken);
        }

        var now = clock.UtcNow;
        var series = new Series
        {
            ChannelId = command.ChannelId,
            Title = string.IsNullOrWhiteSpace(command.Title) ? command.Topic.Trim() : command.Title.Trim(),
            Topic = command.Topic.Trim(),
            ContentType = command.ContentType,
            Language = language,
            LanguageCode = command.LanguageCode,
            PartCount = command.PartCount,
            StartDateLocal = command.StartDateLocal,
            PostingTimesJson = JsonSerializer.Serialize(
                command.PostingTimesLocal.Distinct().OrderBy(t => t).Select(t => t.ToString("HH:mm")).ToArray()),
            TimeZoneId = command.TimeZoneId,
            IsAiGenerated = true,
            Status = generateNow ? SeriesStatus.InProduction : SeriesStatus.Planning,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        for (var i = 0; i < plannedParts.Count && i < slots.Count; i++)
        {
            var part = plannedParts[i];
            var slot = slots[i];

            var ep = new Episode
            {
                SeriesId = series.Id,
                Series = series,
                PartNumber = part.PartNumber,
                DurationTargetSec = 55,
                CaptionTitle = part.WorkingTitle,
                CaptionDescription = part.Summary,
                SourceNote = part.SuggestedSourceNote ?? command.SourceHint,
                TraditionType = command.ContentType == ContentType.Mythology
                    ? (part.TraditionType == TraditionType.NotApplicable ? TraditionType.CanonicalText : part.TraditionType)
                    : TraditionType.NotApplicable,
                IsAiGenerated = true,
                ScheduledLocalDateTime = slot.LocalDateTime,
                ScheduledUtc = slot.UtcDateTime,
                ApprovalStatus = EpisodeApprovalStatus.Draft,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            series.Episodes.Add(ep);
        }

        await repository.AddSeriesAsync(series, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        if (generateNow)
        {
            foreach (var episode in series.Episodes.OrderBy(e => e.PartNumber))
            {
                var draft = await GenerateScriptForEpisodeInternalAsync(series, episode, scriptGenerator, agentRunId, cancellationToken);
                if (!draft.Succeeded)
                {
                    series.Status = SeriesStatus.Planning;
                    await repository.SaveChangesAsync(cancellationToken);
                    return new(true, series, $"Series created, but script drafting stopped: {draft.ErrorMessage}");
                }
            }

            if (series.Episodes.All(e => e.ApprovalStatus >= EpisodeApprovalStatus.ScriptGenerated))
            {
                series.Status = SeriesStatus.Ready;
                series.UpdatedAtUtc = clock.UtcNow;
                await repository.SaveChangesAsync(cancellationToken);
            }
        }

        return new(true, series, null);
    }

    public async Task<(bool Succeeded, string? ErrorMessage)> RegenerateEpisodeScriptAsync(
        Guid seriesId,
        Guid episodeId,
        string userId,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return (false, "Automation is paused. Resume automation to regenerate scripts.");

        var settings = await repository.GetSettingsAsync(cancellationToken);
        IScriptGenerator scriptGenerator;
        try
        {
            scriptGenerator = scriptResolver.Resolve(settings.ActiveScriptProvider);
        }
        catch (InvalidOperationException ex)
        {
            return (false, ex.Message);
        }

        var series = await repository.GetSeriesWithDetailsAsync(seriesId, cancellationToken);
        var episode = series?.Episodes.FirstOrDefault(e => e.Id == episodeId);
        if (series is null || episode is null)
            return (false, "Series or episode not found.");

        var res = await GenerateScriptForEpisodeInternalAsync(series, episode, scriptGenerator, agentRunId, cancellationToken);
        if (!res.Succeeded)
            return res;

        episode.RevokeApprovalIfModified(userId, clock.UtcNow, "Script regenerated by owner.");
        episode.UpdatedAtUtc = clock.UtcNow;
        await repository.SaveChangesAsync(cancellationToken);
        return (true, null);
    }

    private async Task<(bool Succeeded, string? ErrorMessage)> GenerateScriptForEpisodeInternalAsync(
        Series series,
        Episode episode,
        IScriptGenerator scriptGenerator,
        Guid? agentRunId,
        CancellationToken cancellationToken)
    {
        var verifiedUrls = episode.Sources
            .Where(s => s.VerifiedByUser)
            .Select(s => $"{s.Title} ({s.Publisher ?? "source"}): {s.Url}")
            .ToList();

        if (series.ContentType is ContentType.Cricket or ContentType.IndiaNews && verifiedUrls.Count == 0)
        {
            return (false,
                $"{series.ContentType} scripts require at least one verified source link. Fetch sources (RSS), verify the links, save, and then regenerate.");
        }

        if (!string.Equals(scriptGenerator.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            var budgetCheck = await budgetGuard.CanSpendAsync(EstimatedCostPerScriptUsd, cancellationToken);
            if (!budgetCheck.Allowed)
                return (false, budgetCheck.Reason);
        }

        var sw = Stopwatch.StartNew();
        GeneratedScriptResult generated;
        try
        {
            generated = await scriptGenerator.GenerateScriptAsync(
                new ScriptDraftRequest(
                    series.Topic,
                    series.ContentType,
                    series.Language,
                    episode.PartNumber,
                    series.PartCount,
                    episode.CaptionTitle,
                    episode.CaptionDescription,
                    episode.DurationTargetSec,
                    verifiedUrls),
                cancellationToken);
        }
        catch (Exception ex)
        {
            return (false, $"Script generation failed ({scriptGenerator.ProviderName}): {ex.Message}");
        }
        sw.Stop();

        episode.HookText = generated.HookText;
        episode.StoryText = generated.StoryText;
        episode.TeaserOrLessonText = generated.TeaserOrLessonText;
        episode.CaptionTitle = generated.CaptionTitle;
        episode.CaptionDescription = generated.CaptionDescription;
        episode.HashtagsJson = JsonSerializer.Serialize(generated.Hashtags);
        if (!string.IsNullOrWhiteSpace(generated.SourceNote))
            episode.SourceNote = generated.SourceNote;
        if (series.ContentType == ContentType.Mythology && generated.TraditionType != TraditionType.NotApplicable)
            episode.TraditionType = generated.TraditionType;
        episode.RebuildFullNarration();

        episode.Scenes.Clear();
        var avgMs = (episode.DurationTargetSec * 1000) / Math.Max(1, generated.Scenes.Count);
        var startMs = 0;
        foreach (var scene in generated.Scenes.OrderBy(s => s.SceneIndex))
        {
            episode.Scenes.Add(new EpisodeScene
            {
                EpisodeId = episode.Id,
                SceneIndex = scene.SceneIndex,
                NarrationSegment = scene.NarrationSegment,
                ImagePrompt = scene.ImagePrompt,
                MotionPreset = scene.MotionPreset,
                StartMs = startMs,
                DurationMs = avgMs
            });
            startMs += avgMs;
        }

        if (episode.ApprovalStatus == EpisodeApprovalStatus.Draft)
            episode.ApprovalStatus = EpisodeApprovalStatus.ScriptGenerated;

        episode.UpdatedAtUtc = clock.UtcNow;

        episode.JobLogs.Add(new GenerationJobLog
        {
            EpisodeId = episode.Id,
            Stage = GenerationStage.Script,
            ProviderName = generated.ProviderName,
            EstimatedCostUsd = generated.EstimatedCostUsd,
            InputUnits = generated.InputTokens,
            OutputUnits = generated.OutputTokens,
            Status = JobExecutionStatus.Succeeded,
            DurationMs = (int)sw.ElapsedMilliseconds,
            CreatedAtUtc = clock.UtcNow
        });

        await repository.SaveChangesAsync(cancellationToken);

        await budgetGuard.RecordSpendAsync(
            AiSpendCategory.Script,
            generated.ProviderName,
            generated.ModelName,
            generated.InputTokens,
            generated.OutputTokens,
            generated.EstimatedCostUsd,
            series.ChannelId,
            episode.Id,
            agentRunId,
            cancellationToken);

        return (true, null);
    }
}
