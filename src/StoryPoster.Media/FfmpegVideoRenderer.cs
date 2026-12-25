using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace StoryPoster.Media;

public sealed class FfmpegVideoRenderer(
    IOptions<FfmpegOptions> options,
    ILogger<FfmpegVideoRenderer> logger) : IVideoRenderer
{
    private readonly FfmpegOptions _options = options.Value;

    public async Task<(bool Available, string Detail)> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        var ffmpegPath = ResolveExecutable(_options.FfmpegPath, "ffmpeg.exe");
        var ffprobePath = ResolveExecutable(_options.FfprobePath, "ffprobe.exe");

        try
        {
            var (exit, output) = await RunProcessAsync(ffmpegPath, ["-version"], TimeSpan.FromSeconds(10), cancellationToken);
            if (exit != 0)
                return (false, $"ffmpeg exited with code {exit}: {output}");

            var firstLine = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "ffmpeg available";
            var hasLibAss = output.Contains("--enable-libass", StringComparison.OrdinalIgnoreCase)
                            || !output.Contains("--disable-libass", StringComparison.OrdinalIgnoreCase);

            var (probeExit, _) = await RunProcessAsync(ffprobePath, ["-version"], TimeSpan.FromSeconds(10), cancellationToken);
            if (probeExit != 0)
                return (false, "ffmpeg found, but ffprobe is unavailable.");

            return (true, hasLibAss ? firstLine : $"{firstLine} (warning: verify libass support for Hindi captions)");
        }
        catch (Exception ex)
        {
            return (false, $"FFmpeg not found ({ex.Message}). Install Gyan.FFmpeg via winget or set MediaStorage:FfmpegPath.");
        }
    }

    public async Task<TimeSpan?> ProbeAudioDurationAsync(string audioPath, CancellationToken cancellationToken = default)
    {
        try
        {
            var ffprobePath = ResolveExecutable(_options.FfprobePath, "ffprobe.exe");
            var (exit, stdout) = await RunProcessAsync(
                ffprobePath,
                ["-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", audioPath],
                TimeSpan.FromSeconds(15),
                cancellationToken);

            if (exit == 0 && double.TryParse(stdout.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
                return TimeSpan.FromSeconds(seconds);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not probe audio duration for {AudioPath}", audioPath);
        }

        return null;
    }

    public async Task<VideoRenderResult> RenderAsync(VideoRenderRequest request, CancellationToken cancellationToken = default)
    {
        var ffmpegPath = ResolveExecutable(_options.FfmpegPath, "ffmpeg.exe");
        var outDir = Path.GetDirectoryName(request.OutputMp4Path);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        var args = FfmpegCommandBuilder.BuildRenderArguments(request);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.RenderTimeoutSeconds, 30, 600));

        logger.LogInformation("Rendering MP4 with {SceneCount} scenes to {OutputPath}", request.Scenes.Count, request.OutputMp4Path);

        try
        {
            var (exitCode, output) = await RunProcessAsync(ffmpegPath, args, timeout, cancellationToken);
            if (exitCode != 0 || !File.Exists(request.OutputMp4Path))
            {
                return new VideoRenderResult(
                    false,
                    ErrorMessage: $"FFmpeg render failed (exit {exitCode}): {TrimError(output)}",
                    CommandSummary: $"{ffmpegPath} ({args.Count} args)");
            }

            var info = new FileInfo(request.OutputMp4Path);
            return new VideoRenderResult(
                true,
                request.OutputMp4Path,
                info.Length,
                (int)Math.Round(request.TotalDuration.TotalMilliseconds),
                CommandSummary: $"{ffmpegPath} -> {info.Length} bytes");
        }
        catch (Exception ex)
        {
            return new VideoRenderResult(false, ErrorMessage: $"FFmpeg error: {ex.Message}");
        }
    }

    private static string ResolveExecutable(string configured, string windowsExeName)
    {
        if (Path.IsPathRooted(configured) && File.Exists(configured))
            return configured;

        // Check winget Gyan.FFmpeg install location automatically if PATH wasn't refreshed yet.
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetLinks = Path.Combine(localAppData, "Microsoft", "WinGet", "Links", windowsExeName);
        if (File.Exists(wingetLinks))
            return wingetLinks;

        var packagesDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(packagesDir))
        {
            var found = Directory.EnumerateFiles(packagesDir, windowsExeName, SearchOption.AllDirectories)
                .FirstOrDefault(p => p.Contains("Gyan.FFmpeg", StringComparison.OrdinalIgnoreCase));
            if (found is not null)
                return found;
        }

        return configured;
    }

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        var combined = string.IsNullOrWhiteSpace(stdout) ? stderr : $"{stdout}\n{stderr}".Trim();
        return (proc.ExitCode, combined);
    }

    private static string TrimError(string text) =>
        text.Length > 1200 ? text[^1200..] : text;
}
