using StoryPoster.Domain.Enums;

namespace StoryPoster.Media;

public sealed class FfmpegOptions
{
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
    public string FontsDirectory { get; set; } = "assets/fonts";
    public int RenderTimeoutSeconds { get; set; } = 180;
    public double BackgroundMusicVolume { get; set; } = 0.14;
}

public sealed record RenderSceneInput(
    string ImagePath,
    MotionPreset MotionPreset,
    int DurationMs);

public sealed record VideoRenderRequest(
    IReadOnlyList<RenderSceneInput> Scenes,
    string VoiceoverPath,
    string AssSubtitlePath,
    string OutputMp4Path,
    TimeSpan TotalDuration,
    string? BackgroundMusicPath = null,
    double BackgroundMusicVolume = 0.14,
    string? FontsDirectory = null,
    int Width = 1080,
    int Height = 1920,
    int Fps = 30);

public sealed record VideoRenderResult(
    bool Succeeded,
    string? OutputPath = null,
    long SizeBytes = 0,
    int DurationMs = 0,
    string? ErrorMessage = null,
    string? CommandSummary = null);

public interface IVideoRenderer
{
    Task<(bool Available, string Detail)> CheckAvailabilityAsync(CancellationToken cancellationToken = default);
    Task<TimeSpan?> ProbeAudioDurationAsync(string audioPath, CancellationToken cancellationToken = default);
    Task<VideoRenderResult> RenderAsync(VideoRenderRequest request, CancellationToken cancellationToken = default);
}
