using StoryPoster.Domain.Enums;
using StoryPoster.Media;

namespace StoryPoster.Media.Tests;

public class MediaPipelineTests
{
    [Fact]
    public void BuildAss_PreservesHindiDevanagariAndSetsVerticalPlayRes()
    {
        var hindi = "कर्ण ने धर्म और वचन का पालन किया। सच्चा बल विनम्रता में होता है।";
        var ass = AssSubtitleBuilder.BuildAss(hindi, TimeSpan.FromSeconds(12), ContentLanguage.Hindi);

        Assert.Contains("PlayResX: 1080", ass);
        Assert.Contains("PlayResY: 1920", ass);
        Assert.Contains("Nirmala UI", ass);
        Assert.Contains("कर्ण", ass);
        Assert.Contains("धर्म", ass);
        Assert.Contains("Dialogue: 0,", ass);
    }

    [Fact]
    public void BuildCues_AreMonotonicAndCoverTotalDuration()
    {
        var cues = AssSubtitleBuilder.BuildCues(
            "One two three four five six seven eight nine ten eleven twelve",
            TimeSpan.FromSeconds(10),
            wordsPerCue: 4);

        Assert.Equal(3, cues.Count);
        Assert.Equal(TimeSpan.Zero, cues[0].Start);
        Assert.True(cues[0].End <= cues[1].Start.Add(TimeSpan.FromMilliseconds(1)));
        Assert.True(cues[1].End <= cues[2].Start.Add(TimeSpan.FromMilliseconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(10), cues[^1].End);
    }

    [Fact]
    public void EscapeAssText_SanitizesBracesAndNewlines()
    {
        var escaped = AssSubtitleBuilder.EscapeAssText("Hello {world}\nNext line");
        Assert.DoesNotContain("{", escaped);
        Assert.DoesNotContain("}", escaped);
        Assert.Contains("\\N", escaped);
    }

    [Fact]
    public void EscapeFilterPath_EscapesWindowsDriveColonAndBackslashes()
    {
        var escaped = FfmpegCommandBuilder.EscapeFilterPath(@"D:\MyData\captions v1.ass");
        Assert.Equal(@"D\:/MyData/captions v1.ass", escaped);
    }

    [Fact]
    public void BuildRenderArguments_WithMusic_BuildsValidMixAndFastStartMp4()
    {
        var req = new VideoRenderRequest(
            [
                new RenderSceneInput(@"C:\tmp\s1.png", MotionPreset.ZoomIn, 3000),
                new RenderSceneInput(@"C:\tmp\s2.png", MotionPreset.PanUp, 3000)
            ],
            @"C:\tmp\voice.wav",
            @"C:\tmp\subs.ass",
            @"C:\tmp\out.mp4",
            TimeSpan.FromSeconds(6),
            BackgroundMusicPath: @"C:\tmp\bgm.mp3",
            BackgroundMusicVolume: 0.14);

        var args = FfmpegCommandBuilder.BuildRenderArguments(req);
        var joined = string.Join(" ", args);

        Assert.Contains("-stream_loop -1", joined);
        Assert.Contains("concat=n=2:v=1:a=0", joined);
        Assert.Contains("amix=inputs=2:duration=first", joined);
        Assert.Contains("ass='C\\:/tmp/subs.ass'", joined);
        Assert.Contains("-movflags +faststart", joined);
        Assert.Contains("yuv420p", joined);
    }
}
