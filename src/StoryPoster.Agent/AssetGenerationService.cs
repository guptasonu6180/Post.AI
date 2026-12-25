using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public sealed record AssetGenerationResult(
    bool Succeeded,
    int VoiceoversGenerated = 0,
    int ImagesGenerated = 0,
    decimal TotalCostUsd = 0m,
    string? ErrorMessage = null);

public sealed class AssetGenerationService(
    IAgentRepository agentRepo,
    IStoryPosterRepository episodeRepo,
    IVoiceGeneratorResolver voiceResolver,
    IImageGeneratorResolver imageResolver,
    IMediaStorage mediaStorage,
    IKillSwitchGuard killSwitch,
    IAiBudgetGuard budgetGuard,
    IClock clock)
{
    private const decimal EstVoiceCostUsd = 0.015m;
    private const decimal EstImageCostUsd = 0.04m;

    public async Task<AssetGenerationResult> GenerateAllForEpisodeAsync(
        Guid episodeId,
        string userId,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, ErrorMessage: "Automation is paused. Resume automation to generate assets.");

        var episode = await episodeRepo.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, ErrorMessage: "Episode not found.");

        if (string.IsNullOrWhiteSpace(episode.FullNarrationText))
            episode.RebuildFullNarration();

        if (string.IsNullOrWhiteSpace(episode.FullNarrationText))
            return new(false, ErrorMessage: "Episode script is empty. Draft the script before generating voice and images.");

        var voiceRes = await GenerateVoiceInternalAsync(episode, userId, agentRunId, cancellationToken);
        if (!voiceRes.Succeeded)
            return new(false, 0, 0, 0m, voiceRes.ErrorMessage);

        var totalCost = voiceRes.TotalCostUsd;
        var imagesCount = 0;

        foreach (var scene in episode.Scenes.OrderBy(s => s.SceneIndex))
        {
            var imgRes = await GenerateSceneImageInternalAsync(episode, scene, userId, agentRunId, cancellationToken);
            if (!imgRes.Succeeded)
                return new(false, 1, imagesCount, totalCost, imgRes.ErrorMessage);

            imagesCount++;
            totalCost += imgRes.TotalCostUsd;
        }

        // Update scene timing evenly to match voiceover duration when known.
        var activeVoice = episode.Assets
            .Where(a => a.AssetType == AssetType.Voiceover && a.IsActive)
            .OrderByDescending(a => a.Version)
            .FirstOrDefault();

        if (activeVoice?.DurationMs is > 0 && episode.Scenes.Count > 0)
        {
            var perSceneMs = activeVoice.DurationMs.Value / episode.Scenes.Count;
            var cursor = 0;
            foreach (var scene in episode.Scenes.OrderBy(s => s.SceneIndex))
            {
                scene.StartMs = cursor;
                scene.DurationMs = perSceneMs;
                cursor += perSceneMs;
            }
        }

        episode.UpdatedAtUtc = clock.UtcNow;
        await episodeRepo.SaveChangesAsync(cancellationToken);
        return new(true, 1, imagesCount, totalCost);
    }

    public async Task<AssetGenerationResult> RegenerateVoiceoverAsync(
        Guid episodeId,
        string userId,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, ErrorMessage: "Automation is paused.");

        var episode = await episodeRepo.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, ErrorMessage: "Episode not found.");

        if (string.IsNullOrWhiteSpace(episode.FullNarrationText))
            episode.RebuildFullNarration();

        return await GenerateVoiceInternalAsync(episode, userId, agentRunId, cancellationToken);
    }

    public async Task<AssetGenerationResult> RegenerateSceneImageAsync(
        Guid episodeId,
        Guid sceneId,
        string userId,
        Guid? agentRunId = null,
        CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, ErrorMessage: "Automation is paused.");

        var episode = await episodeRepo.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        var scene = episode?.Scenes.FirstOrDefault(s => s.Id == sceneId);
        if (episode is null || scene is null)
            return new(false, ErrorMessage: "Episode or scene not found.");

        return await GenerateSceneImageInternalAsync(episode, scene, userId, agentRunId, cancellationToken);
    }

    private async Task<AssetGenerationResult> GenerateVoiceInternalAsync(
        Episode episode,
        string userId,
        Guid? agentRunId,
        CancellationToken cancellationToken)
    {
        var settings = await agentRepo.GetSettingsAsync(cancellationToken);
        IVoiceGenerator voiceProvider;
        try
        {
            voiceProvider = voiceResolver.Resolve(settings.ActiveVoiceProvider);
        }
        catch (InvalidOperationException ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }

        if (!string.Equals(voiceProvider.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            var budget = await budgetGuard.CanSpendAsync(EstVoiceCostUsd, cancellationToken);
            if (!budget.Allowed)
                return new(false, ErrorMessage: budget.Reason);
        }

        var voiceId = episode.Series.DefaultVoiceId
            ?? (episode.Series.Language == ContentLanguage.Hindi
                ? settings.DefaultHindiVoiceId
                : settings.DefaultEnglishVoiceId);

        var sw = Stopwatch.StartNew();
        var generated = await voiceProvider.GenerateAsync(
            new VoiceGenerationRequest(episode.FullNarrationText, episode.Series.Language, voiceId),
            cancellationToken);
        sw.Stop();

        var existingVoiceAssets = episode.Assets.Where(a => a.AssetType == AssetType.Voiceover).ToList();
        var nextVersion = existingVoiceAssets.Count == 0 ? 1 : existingVoiceAssets.Max(a => a.Version) + 1;
        foreach (var old in existingVoiceAssets)
            old.IsActive = false;

        var ext = generated.ContentType.Contains("wav", StringComparison.OrdinalIgnoreCase) ? "wav" : "mp3";
        var storageKey = $"episodes/{episode.Id:N}/voice_v{nextVersion}.{ext}";

        await using (var ms = new MemoryStream(generated.AudioBytes))
        {
            await mediaStorage.SaveAsync(storageKey, ms, generated.ContentType, cancellationToken);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(generated.AudioBytes));
        var asset = new EpisodeAsset
        {
            EpisodeId = episode.Id,
            AssetType = AssetType.Voiceover,
            ProviderName = generated.ProviderName,
            ModelName = generated.ModelName,
            StorageKey = storageKey,
            ContentType = generated.ContentType,
            SizeBytes = generated.AudioBytes.LongLength,
            Sha256Hash = hash,
            DurationMs = generated.DurationMs,
            Version = nextVersion,
            IsActive = true,
            CreatedAtUtc = clock.UtcNow
        };
        episode.Assets.Add(asset);

        episode.JobLogs.Add(new GenerationJobLog
        {
            EpisodeId = episode.Id,
            Stage = GenerationStage.Voice,
            ProviderName = generated.ProviderName,
            EstimatedCostUsd = generated.EstimatedCostUsd,
            InputUnits = generated.CharacterCount,
            OutputUnits = generated.DurationMs,
            Status = JobExecutionStatus.Succeeded,
            DurationMs = (int)sw.ElapsedMilliseconds,
            CreatedAtUtc = clock.UtcNow
        });

        episode.RevokeApprovalIfModified(userId, clock.UtcNow, "Voiceover regenerated.");
        episode.UpdatedAtUtc = clock.UtcNow;
        await episodeRepo.SaveChangesAsync(cancellationToken);

        await budgetGuard.RecordSpendAsync(
            AiSpendCategory.Voice,
            generated.ProviderName,
            generated.ModelName,
            generated.CharacterCount,
            generated.DurationMs,
            generated.EstimatedCostUsd,
            episode.Series.ChannelId,
            episode.Id,
            agentRunId,
            cancellationToken);

        return new(true, VoiceoversGenerated: 1, TotalCostUsd: generated.EstimatedCostUsd);
    }

    private async Task<AssetGenerationResult> GenerateSceneImageInternalAsync(
        Episode episode,
        EpisodeScene scene,
        string userId,
        Guid? agentRunId,
        CancellationToken cancellationToken)
    {
        var settings = await agentRepo.GetSettingsAsync(cancellationToken);
        IImageGenerator imageProvider;
        try
        {
            imageProvider = imageResolver.Resolve(settings.ActiveImageProvider);
        }
        catch (InvalidOperationException ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }

        if (!string.Equals(imageProvider.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            var budget = await budgetGuard.CanSpendAsync(EstImageCostUsd, cancellationToken);
            if (!budget.Allowed)
                return new(false, ErrorMessage: budget.Reason);
        }

        var sw = Stopwatch.StartNew();
        var generated = await imageProvider.GenerateAsync(
            new ImageGenerationRequest(scene.ImagePrompt, episode.Series.DefaultStylePrompt, 540, 960),
            cancellationToken);
        sw.Stop();

        var existingForScene = episode.Assets
            .Where(a => a.AssetType == AssetType.SceneImage && a.SceneId == scene.Id)
            .ToList();
        var nextVersion = existingForScene.Count == 0 ? 1 : existingForScene.Max(a => a.Version) + 1;
        foreach (var old in existingForScene)
            old.IsActive = false;

        var storageKey = $"episodes/{episode.Id:N}/scene_{scene.SceneIndex}_v{nextVersion}.png";
        await using (var ms = new MemoryStream(generated.ImageBytes))
        {
            await mediaStorage.SaveAsync(storageKey, ms, generated.ContentType, cancellationToken);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(generated.ImageBytes));
        var asset = new EpisodeAsset
        {
            EpisodeId = episode.Id,
            SceneId = scene.Id,
            AssetType = AssetType.SceneImage,
            ProviderName = generated.ProviderName,
            ModelName = generated.ModelName,
            StorageKey = storageKey,
            ContentType = generated.ContentType,
            SizeBytes = generated.ImageBytes.LongLength,
            Sha256Hash = hash,
            Version = nextVersion,
            IsActive = true,
            CreatedAtUtc = clock.UtcNow
        };
        episode.Assets.Add(asset);
        scene.ActiveImageAssetId = asset.Id;
        scene.ActiveImageAsset = asset;

        episode.JobLogs.Add(new GenerationJobLog
        {
            EpisodeId = episode.Id,
            Stage = GenerationStage.Images,
            ProviderName = generated.ProviderName,
            EstimatedCostUsd = generated.EstimatedCostUsd,
            InputUnits = 1,
            OutputUnits = 1,
            Status = JobExecutionStatus.Succeeded,
            DurationMs = (int)sw.ElapsedMilliseconds,
            CreatedAtUtc = clock.UtcNow
        });

        episode.RevokeApprovalIfModified(userId, clock.UtcNow, $"Scene {scene.SceneIndex} image regenerated.");
        episode.UpdatedAtUtc = clock.UtcNow;
        await episodeRepo.SaveChangesAsync(cancellationToken);

        await budgetGuard.RecordSpendAsync(
            AiSpendCategory.Image,
            generated.ProviderName,
            generated.ModelName,
            1,
            1,
            generated.EstimatedCostUsd,
            episode.Series.ChannelId,
            episode.Id,
            agentRunId,
            cancellationToken);

        return new(true, ImagesGenerated: 1, TotalCostUsd: generated.EstimatedCostUsd);
    }
}
