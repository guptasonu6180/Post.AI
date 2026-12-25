using System.Globalization;
using System.Text;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Media;

public static class FfmpegCommandBuilder
{
    public static IReadOnlyList<string> BuildRenderArguments(VideoRenderRequest request)
    {
        if (request.Scenes.Count == 0)
            throw new ArgumentException("At least one scene image is required to render a video.", nameof(request));

        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "warning" };

        foreach (var scene in request.Scenes)
        {
            args.Add("-i");
            args.Add(scene.ImagePath);
        }

        var voiceInputIndex = request.Scenes.Count;
        args.Add("-i");
        args.Add(request.VoiceoverPath);

        var hasMusic = !string.IsNullOrWhiteSpace(request.BackgroundMusicPath);
        var musicInputIndex = voiceInputIndex + 1;
        if (hasMusic)
        {
            args.Add("-stream_loop");
            args.Add("-1");
            args.Add("-i");
            args.Add(request.BackgroundMusicPath!);
        }

        var totalSeconds = Math.Max(1.0, request.TotalDuration.TotalSeconds);
        var filterComplex = BuildFilterComplex(request, voiceInputIndex, hasMusic ? musicInputIndex : null, totalSeconds);

        args.Add("-filter_complex");
        args.Add(filterComplex);

        args.Add("-map");
        args.Add("[vout]");
        args.Add("-map");
        args.Add("[aout]");

        args.Add("-t");
        args.Add(totalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-preset");
        args.Add("veryfast");
        args.Add("-crf");
        args.Add("22");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-r");
        args.Add(request.Fps.ToString(CultureInfo.InvariantCulture));
        args.Add("-c:a");
        args.Add("aac");
        args.Add("-ar");
        args.Add("48000");
        args.Add("-b:a");
        args.Add("192k");
        args.Add("-movflags");
        args.Add("+faststart");
        args.Add(request.OutputMp4Path);

        return args;
    }

    public static string BuildFilterComplex(
        VideoRenderRequest request,
        int voiceInputIndex,
        int? musicInputIndex,
        double totalSeconds)
    {
        var sb = new StringBuilder();
        var totalFramesNeeded = (int)Math.Ceiling(totalSeconds * request.Fps);
        var assignedFrames = 0;

        for (var i = 0; i < request.Scenes.Count; i++)
        {
            var scene = request.Scenes[i];
            var frames = i == request.Scenes.Count - 1
                ? Math.Max(request.Fps, totalFramesNeeded - assignedFrames)
                : Math.Max(request.Fps, (int)Math.Round(Math.Max(1000, scene.DurationMs) / 1000.0 * request.Fps));
            assignedFrames += frames;

            var zoomPan = BuildZoomPanExpression(scene.MotionPreset, frames, request.Width, request.Height, request.Fps);
            sb.Append($"[{i}:v]scale={request.Width}:{request.Height}:force_original_aspect_ratio=increase,");
            sb.Append($"crop={request.Width}:{request.Height},setsar=1,");
            sb.Append($"{zoomPan},format=yuv420p[v{i}];");
        }

        if (request.Scenes.Count == 1)
        {
            sb.Append("[v0]");
        }
        else
        {
            for (var i = 0; i < request.Scenes.Count; i++)
                sb.Append($"[v{i}]");
            sb.Append($"concat=n={request.Scenes.Count}:v=1:a=0");
        }

        var escapedAss = EscapeFilterPath(request.AssSubtitlePath);
        sb.Append($"ass='{escapedAss}'");
        if (!string.IsNullOrWhiteSpace(request.FontsDirectory) && Directory.Exists(request.FontsDirectory))
        {
            sb.Append($":fontsdir='{EscapeFilterPath(request.FontsDirectory)}'");
        }
        sb.Append("[vout];");

        if (musicInputIndex.HasValue)
        {
            var fadeStart = Math.Max(0.0, totalSeconds - 1.5).ToString("0.###", CultureInfo.InvariantCulture);
            var musicVol = Math.Clamp(request.BackgroundMusicVolume, 0.02, 0.5).ToString("0.###", CultureInfo.InvariantCulture);
            sb.Append($"[{musicInputIndex.Value}:a]volume={musicVol},afade=t=out:st={fadeStart}:d=1.5[bgm];");
            sb.Append($"[{voiceInputIndex}:a][bgm]amix=inputs=2:duration=first:dropout_transition=2:normalize=0[aout]");
        }
        else
        {
            sb.Append($"[{voiceInputIndex}:a]volume=1.0[aout]");
        }

        return sb.ToString();
    }

    public static string BuildZoomPanExpression(MotionPreset preset, int frames, int width, int height, int fps)
    {
        var denom = Math.Max(1, frames - 1);
        var zoomExpr = preset switch
        {
            MotionPreset.ZoomIn => $"min(1.0+0.10*on/{denom},1.10)",
            MotionPreset.ZoomOut => $"max(1.10-0.10*on/{denom},1.0)",
            MotionPreset.Static => "1.0",
            _ => "1.08"
        };

        var xExpr = preset switch
        {
            MotionPreset.PanLeft => $"(iw-iw/zoom)*(1-on/{denom})",
            MotionPreset.PanRight => $"(iw-iw/zoom)*(on/{denom})",
            _ => "iw/2-(iw/zoom/2)"
        };

        var yExpr = preset switch
        {
            MotionPreset.PanUp => $"(ih-ih/zoom)*(1-on/{denom})",
            MotionPreset.PanDown => $"(ih-ih/zoom)*(on/{denom})",
            _ => "ih/2-(ih/zoom/2)"
        };

        return $"zoompan=z='{zoomExpr}':x='{xExpr}':y='{yExpr}':d={frames}:s={width}x{height}:fps={fps}";
    }

    /// <summary>
    /// Escapes Windows/POSIX paths for FFmpeg libass filter options (inside single quotes).
    /// </summary>
    public static string EscapeFilterPath(string path) =>
        path.Replace('\\', '/')
            .Replace(":", "\\:")
            .Replace("'", "'\\''");
}
