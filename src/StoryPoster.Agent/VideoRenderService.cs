using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Media;

namespace StoryPoster.Agent;

public sealed record VideoBuildResult(
    bool Succeeded,
    Guid? VideoAssetId = null,
    long SizeBytes = 0,
    int DurationMs = 0,
    string? ErrorMessage = null);

public sealed class VideoRenderService(
    IStoryPosterRepository episodeRepo,
    IMediaStorage mediaStorage,
    IVideoRenderer videoRenderer,
    IKillSwitchGuard killSwitch,
    IClock clock)
{
    public Task<(bool Available, string Detail)> CheckFfmpegAsync(CancellationToken cancellationToken = default) =>
        videoRenderer.CheckAvailabilityAsync(cancellationToken);

    public async Task<VideoBuildResult> RenderEpisodeVideoAsync(
        Guid episodeId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        if (await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, ErrorMessage: "Automation is paused. Resume automation to render videos.");

        var (available, detail) = await videoRenderer.CheckAvailabilityAsync(cancellationToken);
        if (!available)
            return new(false, ErrorMessage: detail);

        var episode = await episodeRepo.GetEpisodeWithDetailsAsync(episodeId, cancellationToken);
        if (episode is null)
            return new(false, ErrorMessage: "Episode not found.");

        var activeVoice = episode.Assets
            .Where(a => a.AssetType == AssetType.Voiceover && a.IsActive)
            .OrderByDescending(a => a.Version)
            .FirstOrDefault();

        if (activeVoice is null)
            return new(false, ErrorMessage: "No active voiceover found. Click 'Generate Voice & Images' first.");

        var voicePath = mediaStorage.TryGetLocalPath(activeVoice.StorageKey);
        if (string.IsNullOrEmpty(voicePath) || !File.Exists(voicePath))
            return new(false, ErrorMessage: "Voiceover file is missing on local disk.");

        var sceneInputs = new List<RenderSceneInput>();
        foreach (var scene in episode.Scenes.OrderBy(s => s.SceneIndex))
        {
            var imgAsset = episode.Assets.FirstOrDefault(a => a.Id == scene.ActiveImageAssetId && a.IsActive);
            if (imgAsset is null)
                return new(false, ErrorMessage: $"Scene {scene.SceneIndex} has no generated image yet. Click 'Generate Voice & Images' first.");

            var imgPath = mediaStorage.TryGetLocalPath(imgAsset.StorageKey);
            if (string.IsNullOrEmpty(imgPath) || !File.Exists(imgPath))
                return new(false, ErrorMessage: $"Image file for Scene {scene.SceneIndex} is missing on local disk.");

            sceneInputs.Add(new RenderSceneInput(imgPath, scene.MotionPreset, Math.Max(1000, scene.DurationMs)));
        }

        if (sceneInputs.Count == 0)
            return new(false, ErrorMessage: "Episode has no visual scenes to render.");

        // Probe real audio duration with ffprobe so captions and video match the exact spoken audio.
        var probedDuration = await videoRenderer.ProbeAudioDurationAsync(voicePath, cancellationToken);
        var totalDuration = probedDuration
            ?? TimeSpan.FromMilliseconds(Math.Max(3000, activeVoice.DurationMs ?? 5000));

        // 1. Build UTF-8 .ass captions (Devanagari-safe with libass + HarfBuzz).
        if (string.IsNullOrWhiteSpace(episode.FullNarrationText))
            episode.RebuildFullNarration();

        var assText = AssSubtitleBuilder.BuildAss(
            episode.FullNarrationText,
            totalDuration,
            episode.Series.Language);

        var assBytes = Encoding.UTF8.GetBytes(assText);
        var existingAss = episode.Assets.Where(a => a.AssetType == AssetType.SubtitlesAss).ToList();
        var nextAssVersion = existingAss.Count == 0 ? 1 : existingAss.Max(a => a.Version) + 1;
        foreach (var old in existingAss)
            old.IsActive = false;

        var assKey = $"episodes/{episode.Id:N}/captions_v{nextAssVersion}.ass";
        await using (var ms = new MemoryStream(assBytes))
        {
            await mediaStorage.SaveAsync(assKey, ms, "text/plain; charset=utf-8", cancellationToken);
        }

        var assPath = mediaStorage.TryGetLocalPath(assKey)!;
        episode.Assets.Add(new EpisodeAsset
        {
            EpisodeId = episode.Id,
            AssetType = AssetType.SubtitlesAss,
            ProviderName = "AssSubtitleBuilder",
            ModelName = "libass-utf8-v1",
            StorageKey = assKey,
            ContentType = "text/plain; charset=utf-8",
            SizeBytes = assBytes.LongLength,
            Sha256Hash = Convert.ToHexStringLower(SHA256.HashData(assBytes)),
            DurationMs = (int)Math.Round(totalDuration.TotalMilliseconds),
            Version = nextAssVersion,
            IsActive = true,
            CreatedAtUtc = clock.UtcNow
        });

        // 2. Optional licensed background music track.
        string? bgmPath = null;
        if (episode.MusicTrack is not null && !string.IsNullOrWhiteSpace(episode.MusicTrack.StorageKey))
        {
            var candidate = mediaStorage.TryGetLocalPath(episode.MusicTrack.StorageKey);
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                bgmPath = candidate;
            else if (File.Exists(episode.MusicTrack.StorageKey))
                bgmPath = episode.MusicTrack.StorageKey;
        }

        // 3. Render 1080x1920 H.264 MP4 via FFmpeg.
        var existingVideos = episode.Assets.Where(a => a.AssetType == AssetType.FinalVideo).ToList();
        var nextVideoVersion = existingVideos.Count == 0 ? 1 : existingVideos.Max(a => a.Version) + 1;
        var videoKey = $"episodes/{episode.Id:N}/final_v{nextVideoVersion}.mp4";
        var outputPath = mediaStorage.TryGetLocalPath(videoKey)!;

        var sw = Stopwatch.StartNew();
        var renderResult = await videoRenderer.RenderAsync(
            new VideoRenderRequest(
                sceneInputs,
                voicePath,
                assPath,
                outputPath,
                totalDuration,
                bgmPath),
            cancellationToken);
        sw.Stop();

        if (!renderResult.Succeeded)
        {
            episode.JobLogs.Add(new GenerationJobLog
            {
                EpisodeId = episode.Id,
                Stage = GenerationStage.Render,
                ProviderName = "FFmpeg",
                Status = JobExecutionStatus.Failed,
                ErrorDetail = renderResult.ErrorMessage,
                DurationMs = (int)sw.ElapsedMilliseconds,
                CreatedAtUtc = clock.UtcNow
            });
            await episodeRepo.SaveChangesAsync(cancellationToken);
            return new(false, ErrorMessage: renderResult.ErrorMessage);
        }

        foreach (var old in existingVideos)
            old.IsActive = false;

        string videoHash;
        await using (var fs = File.OpenRead(outputPath))
        {
            videoHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, cancellationToken));
        }

        var videoAsset = new EpisodeAsset
        {
            EpisodeId = episode.Id,
            AssetType = AssetType.FinalVideo,
            ProviderName = "FFmpeg",
            ModelName = "libx264-1080x1920-30fps",
            StorageKey = videoKey,
            ContentType = "video/mp4",
            SizeBytes = renderResult.SizeBytes,
            Sha256Hash = videoHash,
            DurationMs = renderResult.DurationMs,
            Version = nextVideoVersion,
            IsActive = true,
            CreatedAtUtc = clock.UtcNow
        };
        episode.Assets.Add(videoAsset);

        episode.JobLogs.Add(new GenerationJobLog
        {
            EpisodeId = episode.Id,
            Stage = GenerationStage.Render,
            ProviderName = "FFmpeg",
            Status = JobExecutionStatus.Succeeded,
            OutputUnits = renderResult.DurationMs,
            DurationMs = (int)sw.ElapsedMilliseconds,
            CreatedAtUtc = clock.UtcNow
        });

        // Auto-revoke prior approval if a new video version was rendered; otherwise move to ReadyForReview.
        if (!episode.RevokeApprovalIfModified(userId, clock.UtcNow, "New video version rendered."))
        {
            if (episode.ApprovalStatus is EpisodeApprovalStatus.Draft
                or EpisodeApprovalStatus.ScriptGenerated
                or EpisodeApprovalStatus.AssetsGenerating
                or EpisodeApprovalStatus.NeedsRegen)
            {
                episode.ApprovalStatus = EpisodeApprovalStatus.ReadyForReview;
            }
        }

        episode.UpdatedAtUtc = clock.UtcNow;
        await episodeRepo.SaveChangesAsync(cancellationToken);

        return new(true, videoAsset.Id, renderResult.SizeBytes, renderResult.DurationMs);
    }
}
