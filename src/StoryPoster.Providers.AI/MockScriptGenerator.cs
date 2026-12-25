using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

public sealed class MockScriptGenerator : IScriptGenerator
{
    public string ProviderName => "Mock";

    public Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(
        ScriptPlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var parts = new List<PlannedPart>(request.PartCount);
        var defaultSource = request.ContentType == ContentType.Mythology
            ? (string.IsNullOrWhiteSpace(request.SourceHint)
                ? "BORI Critical Edition / Ganguli translation (verify specific parva before approval)"
                : request.SourceHint)
            : request.SourceHint;

        for (var i = 1; i <= request.PartCount; i++)
        {
            var title = request.Language == ContentLanguage.Hindi
                ? $"{request.Topic} — भाग {i}"
                : $"{request.Topic} — Part {i}";

            var summary = i == 1
                ? $"Opening tension and context for {request.Topic}."
                : i == request.PartCount
                    ? $"Resolution and lasting life lesson from {request.Topic}."
                    : $"Turning point #{i} showing choices, dharma, and consequences.";

            parts.Add(new PlannedPart(
                i,
                title,
                summary,
                defaultSource,
                request.ContentType == ContentType.Mythology
                    ? TraditionType.CanonicalText
                    : TraditionType.NotApplicable));
        }

        return Task.FromResult<IReadOnlyList<PlannedPart>>(parts);
    }

    public Task<GeneratedScriptResult> GenerateScriptAsync(
        ScriptDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var isFinal = request.PartNumber == request.TotalParts;
        var isHindi = request.Language == ContentLanguage.Hindi;

        string hook, story, closing, captionTitle, captionDesc;
        string[] hashtags;

        if (isHindi)
        {
            hook = $"{request.Topic} की इस कहानी के भाग {request.PartNumber} में एक ऐसा निर्णय है जो सब कुछ बदल देता है।";
            story = $"[ड्राफ्ट — Mock] {request.PartSummary} महाभारत के प्रसंगों को सम्मानपूर्वक प्रस्तुत करते हुए, यह भाग दिखाता है कि अहंकार और धर्म के बीच चुनना कितना कठिन होता है।";
            closing = isFinal
                ? "सीख: सच्चा बल क्रोध में नहीं, बल्कि विवेक और शांत मन में होता है। स्रोत नोट सत्यापित करके ही प्रकाशित करें।"
                : $"आगे क्या हुआ? भाग {request.PartNumber + 1} में देखिए।";
            captionTitle = $"{request.Topic} | भाग {request.PartNumber}/{request.TotalParts}";
            captionDesc = $"{hook} {closing} (AI-सहायता प्राप्त ड्राफ्ट — समीक्षा आवश्यक)";
            hashtags = ["#Mahabharata", "#HindiStories", "#Dharma", "#LifeLessons", "#Shorts"];
        }
        else
        {
            hook = $"In Part {request.PartNumber} of {request.Topic}, one difficult choice changes the entire course of events.";
            story = $"[Mock Draft] {request.PartSummary} Told respectfully with clear framing, this moment highlights the tension between ambition, duty, and foresight.";
            closing = isFinal
                ? "Key lesson: lasting wisdom comes from pause and self-control before pride takes over."
                : $"Wait until you see the turning point in Part {request.PartNumber + 1}.";
            captionTitle = $"{request.Topic} — Part {request.PartNumber}/{request.TotalParts}";
            captionDesc = $"{hook} {closing}";
            hashtags = ["#Mahabharata", "#IndianMythology", "#Wisdom", "#Shorts", "#Storytime"];
        }

        var presets = new[]
        {
            MotionPreset.ZoomIn, MotionPreset.PanUp, MotionPreset.ZoomOut,
            MotionPreset.PanLeft, MotionPreset.ZoomIn, MotionPreset.PanRight
        };

        var scenes = new List<GeneratedSceneSpec>
        {
            new(1, hook, $"Epic painterly vertical 9:16 illustration opening scene for {request.Topic}, warm dramatic lighting, respectful traditional Indian aesthetic, no text", presets[0]),
            new(2, story[..Math.Min(story.Length, 95)], $"Cinematic vertical 9:16 depiction of royal court tension for {request.Topic}, golden dusk glow, intricate textiles, no text", presets[1]),
            new(3, story, $"Symbolic close-up vertical 9:16 scene illustrating duty vs desire in {request.Topic}, oil-painting style, dignified expressions, no text", presets[2]),
            new(4, closing, $"Serene vertical 9:16 sunrise motif symbolizing timeless wisdom for {request.Topic}, subtle warm palette, minimalist composition, no text", presets[3])
        };

        var sourceNote = request.ContentType == ContentType.Mythology
            ? "BORI Critical Edition / verify exact parva & folk variations before approval"
            : null;

        return Task.FromResult(new GeneratedScriptResult(
            hook,
            story,
            closing,
            captionTitle,
            captionDesc,
            hashtags,
            sourceNote,
            request.ContentType == ContentType.Mythology ? TraditionType.CanonicalText : TraditionType.NotApplicable,
            scenes,
            ProviderName,
            "mock-script-v1",
            120,
            240,
            0m));
    }
}
