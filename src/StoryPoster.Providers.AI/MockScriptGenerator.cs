using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Zero-cost deterministic script generator with content-type-specific prompts, visual styles,
/// and topic-derived hashtags. Still enforces verified sources for Cricket &amp; India News.
/// </summary>
public sealed class MockScriptGenerator : IScriptGenerator
{
    public string ProviderName => "Mock";

    public Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(
        ScriptPlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var parts = new List<PlannedPart>(request.PartCount);
        var defaultSource = request.ContentType switch
        {
            ContentType.Mythology => string.IsNullOrWhiteSpace(request.SourceHint)
                ? "BORI Critical Edition / verify specific parva & folk variations before approval"
                : request.SourceHint,
            ContentType.Cricket or ContentType.IndiaNews => request.SourceHint,
            _ => request.SourceHint
        };

        for (var i = 1; i <= request.PartCount; i++)
        {
            var title = request.Language == ContentLanguage.Hindi
                ? $"{request.Topic} — भाग {i}"
                : $"{request.Topic} — Part {i}";

            var summary = request.ContentType switch
            {
                ContentType.Cricket => $"Key verified storyline #{i} for {request.Topic} (no invented scores or quotes).",
                ContentType.IndiaNews => $"Verified factual update #{i} on {request.Topic} (neutral summary only).",
                ContentType.Mythology => i == request.PartCount
                    ? $"Resolution and lasting life lesson from {request.Topic}."
                    : $"Context and turning point #{i} showing dharma and choices in {request.Topic}.",
                _ => i == request.PartCount
                    ? $"Closing twist and takeaway for {request.Topic}."
                    : $"Story beat #{i} developing {request.Topic}."
            };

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
        // Hard rule: Cricket & India News scripts require verified sources even in Mock mode.
        ScriptPromptBuilder.EnsureVerifiedSourcesIfRequired(request.ContentType, request.VerifiedSources);

        var isFinal = request.PartNumber == request.TotalParts;
        var isHindi = request.Language == ContentLanguage.Hindi;
        var hashtags = ScriptPromptBuilder.BuildDefaultHashtags(request.Topic, request.ContentType, request.Language);

        string hook, story, closing, captionTitle, captionDesc, visualMood;
        string? sourceNote = null;
        var tradition = TraditionType.NotApplicable;

        switch (request.ContentType)
        {
            case ContentType.Mythology:
                tradition = TraditionType.CanonicalText;
                sourceNote = "BORI Critical Edition / verify exact parva & folk variations before approval";
                visualMood = "epic painterly traditional Indian illustration, dignified warm dusk lighting, no text";
                if (isHindi)
                {
                    hook = $"{request.Topic} की इस कथा के भाग {request.PartNumber} में एक ऐसा निर्णय है जो सब कुछ बदल देता है।";
                    story = $"[ड्राफ्ट — Mock] {request.PartSummary} परंपरागत स्रोतों के सम्मान के साथ प्रस्तुत यह प्रसंग धर्म और विवेक की परीक्षा दिखाता है।";
                    closing = isFinal ? "सीख: सच्चा बल क्रोध में नहीं, शांत विवेक में होता है।" : $"आगे क्या हुआ? भाग {request.PartNumber + 1} में देखिए।";
                }
                else
                {
                    hook = $"In Part {request.PartNumber} of {request.Topic}, one difficult choice changes everything.";
                    story = $"[Mock Draft] {request.PartSummary} Told respectfully, this moment reflects the tension between pride, duty, and foresight.";
                    closing = isFinal ? "Key lesson: lasting wisdom comes from pause before pride takes over." : $"Wait until Part {request.PartNumber + 1}.";
                }
                break;

            case ContentType.Cricket:
                sourceNote = $"Verified sources: {string.Join(" | ", request.VerifiedSources!)}";
                visualMood = "original stylized cricket editorial illustration, stadium floodlights, NO broadcast footage, no logos, no text";
                hook = isHindi
                    ? $"{request.Topic} — भाग {request.PartNumber}: आइए सत्यापित रिपोर्ट से मुख्य तथ्य जानते हैं।"
                    : $"{request.Topic} — Part {request.PartNumber}: here is the verified story behind the headline.";
                story = $"[Mock Draft — Verified Sources Only] {string.Join("; ", request.VerifiedSources!.Take(2))}. Review linked sources before adding exact figures or quotes.";
                closing = isFinal
                    ? (isHindi ? "स्रोत लिंक जाँच कर ही स्वीकृत करें।" : "Verify every linked source above before approving.")
                    : (isHindi ? $"अगला अपडेट भाग {request.PartNumber + 1} में।" : $"More verified context in Part {request.PartNumber + 1}.");
                break;

            case ContentType.IndiaNews:
                sourceNote = $"Verified sources: {string.Join(" | ", request.VerifiedSources!)}";
                visualMood = "clean modern Indian editorial illustration, neutral documentary tone, NO copyrighted photos, no text";
                hook = isHindi
                    ? $"{request.Topic} पर अब तक के मुख्य सत्यापित तथ्य (भाग {request.PartNumber})।"
                    : $"Key verified facts on {request.Topic} (Part {request.PartNumber}).";
                story = $"[Mock Draft — Neutral Summary] Sources cited: {string.Join("; ", request.VerifiedSources!.Take(2))}. Do not invent quotes or figures.";
                closing = isFinal
                    ? (isHindi ? "सभी स्रोत लिंक जांच कर स्वीकृति दें।" : "Review cited official sources before approval.")
                    : (isHindi ? $"विस्तार भाग {request.PartNumber + 1} में।" : $"Continued in Part {request.PartNumber + 1}.");
                break;

            default:
                visualMood = "cinematic warm stylized vertical illustration, expressive lighting, no text";
                hook = isHindi
                    ? $"{request.Topic} की कहानी का भाग {request.PartNumber} एक अनोखे सवाल से शुरू होता है।"
                    : $"Part {request.PartNumber} of {request.Topic} starts with an unexpected turning point.";
                story = $"[Mock Draft] {request.PartSummary} A concise everyday narrative built to hold attention for 45–60 seconds.";
                closing = isFinal
                    ? (isHindi ? "सीख: छोटे फैसले ही बड़ा बदलाव लाते हैं।" : "Takeaway: small deliberate choices shape the bigger story.")
                    : (isHindi ? $"आगे भाग {request.PartNumber + 1} में।" : $"Stay tuned for Part {request.PartNumber + 1}.");
                break;
        }

        captionTitle = isHindi
            ? $"{request.Topic} | भाग {request.PartNumber}/{request.TotalParts}"
            : $"{request.Topic} — Part {request.PartNumber}/{request.TotalParts}";
        captionDesc = $"{hook} {closing}";

        var scenes = new List<GeneratedSceneSpec>
        {
            new(1, hook, $"Opening vertical 9:16 scene for {request.Topic}, {visualMood}", MotionPreset.ZoomIn),
            new(2, story[..Math.Min(story.Length, 95)], $"Mid-story vertical 9:16 visual for {request.Topic}, {visualMood}", MotionPreset.PanUp),
            new(3, story, $"Focused vertical 9:16 detail scene for {request.Topic}, {visualMood}", MotionPreset.ZoomOut),
            new(4, closing, $"Closing vertical 9:16 visual symbolizing the takeaway of {request.Topic}, {visualMood}", MotionPreset.PanRight)
        };

        return Task.FromResult(new GeneratedScriptResult(
            hook, story, closing, captionTitle, captionDesc, hashtags, sourceNote, tradition,
            scenes, ProviderName, "mock-script-v2", 120, 240, 0m));
    }
}
