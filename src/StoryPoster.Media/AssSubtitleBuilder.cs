using System.Text;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Media;

public sealed record CaptionCue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>
/// Builds UTF-8 Advanced SubStation Alpha (.ass) subtitles for 1080x1920 vertical shorts.
/// Designed for libass + HarfBuzz so Hindi (Devanagari) conjuncts and matras shape properly.
/// Safe bottom margin keeps captions above YouTube Shorts / Reels UI overlays.
/// </summary>
public static class AssSubtitleBuilder
{
    public const int CanvasWidth = 1080;
    public const int CanvasHeight = 1920;

    public static string BuildAss(
        string narrationText,
        TimeSpan totalDuration,
        ContentLanguage language,
        string? fontFamilyOverride = null,
        int wordsPerCue = 5)
    {
        if (totalDuration <= TimeSpan.Zero)
            totalDuration = TimeSpan.FromSeconds(5);

        var fontName = !string.IsNullOrWhiteSpace(fontFamilyOverride)
            ? fontFamilyOverride.Trim()
            : language == ContentLanguage.Hindi
                ? "Nirmala UI"
                : "Segoe UI";

        var cues = BuildCues(narrationText, totalDuration, wordsPerCue);

        var sb = new StringBuilder();
        sb.AppendLine("[Script Info]");
        sb.AppendLine("Title: StoryPoster Captions");
        sb.AppendLine("ScriptType: v4.00+");
        sb.AppendLine($"PlayResX: {CanvasWidth}");
        sb.AppendLine($"PlayResY: {CanvasHeight}");
        sb.AppendLine("WrapStyle: 0");
        sb.AppendLine("ScaledBorderAndShadow: yes");
        sb.AppendLine();
        sb.AppendLine("[V4+ Styles]");
        sb.AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        // Alignment 2 = bottom center, MarginV 380 keeps clear of Shorts/Reels UI buttons.
        sb.AppendLine($"Style: Default,{fontName},62,&H00FFFFFF,&H003EE9FF,&H00121218,&H80000000,-1,0,0,0,100,100,0,0,1,4,2,2,80,80,380,1");
        sb.AppendLine();
        sb.AppendLine("[Events]");
        sb.AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

        foreach (var cue in cues)
        {
            var start = FormatAssTime(cue.Start);
            var end = FormatAssTime(cue.End);
            var escaped = EscapeAssText(cue.Text);
            sb.AppendLine($"Dialogue: 0,{start},{end},Default,,0,0,0,,{escaped}");
        }

        return sb.ToString();
    }

    public static IReadOnlyList<CaptionCue> BuildCues(
        string narrationText,
        TimeSpan totalDuration,
        int wordsPerCue = 5)
    {
        wordsPerCue = Math.Clamp(wordsPerCue, 2, 10);
        var words = narrationText
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (words.Length == 0)
            return [];

        var chunks = new List<string>();
        for (var i = 0; i < words.Length; i += wordsPerCue)
        {
            var take = Math.Min(wordsPerCue, words.Length - i);
            chunks.Add(string.Join(" ", words, i, take));
        }

        // Allocate timing proportionally by character length so longer phrases stay readable.
        var totalWeight = chunks.Sum(c => Math.Max(4, c.Length));
        var cues = new List<CaptionCue>(chunks.Count);
        var cursorMs = 0.0;
        var totalMs = totalDuration.TotalMilliseconds;

        for (var i = 0; i < chunks.Count; i++)
        {
            var weight = Math.Max(4, chunks[i].Length);
            var sliceMs = i == chunks.Count - 1
                ? totalMs - cursorMs
                : (totalMs * weight) / totalWeight;

            var endMs = Math.Min(totalMs, Math.Max(cursorMs + 250, cursorMs + sliceMs));
            cues.Add(new CaptionCue(
                TimeSpan.FromMilliseconds(cursorMs),
                TimeSpan.FromMilliseconds(endMs),
                chunks[i]));
            cursorMs = endMs;
        }

        return cues;
    }

    public static string FormatAssTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;

        var totalHours = (int)time.TotalHours;
        var centiseconds = time.Milliseconds / 10;
        return $"{totalHours}:{time.Minutes:D2}:{time.Seconds:D2}.{centiseconds:D2}";
    }

    public static string EscapeAssText(string text) =>
        text.Replace("\\", "\\\\")
            .Replace("{", "(")
            .Replace("}", ")")
            .Replace("\r\n", "\\N")
            .Replace("\n", "\\N");
}
