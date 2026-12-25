using System.Text.Json;
using System.Text.RegularExpressions;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Builds content-type-aware and topic-aware prompts &amp; hashtags for Mythology, Cricket, India News, and General Stories.
/// Enforces verified-source-only grounding for Cricket and India News.
/// </summary>
public static partial class ScriptPromptBuilder
{
    public static void EnsureVerifiedSourcesIfRequired(ContentType contentType, IReadOnlyList<string>? verifiedSources)
    {
        if (contentType is ContentType.Cricket or ContentType.IndiaNews)
        {
            var usable = verifiedSources?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? [];
            if (usable.Count == 0)
            {
                throw new InvalidOperationException(
                    $"{contentType} script generation requires at least one verified source link. Fetch and verify sources first; ungrounded {contentType} scripts are blocked.");
            }
        }
    }

    public static string BuildSystemPrompt(ContentType contentType, ContentLanguage language)
    {
        var langRule = language == ContentLanguage.Hindi
            ? "Write all spoken script text, title, and description in natural Hindi (Devanagari). Keep image prompts in English."
            : "Write all spoken script text, title, and description in crisp Indian English.";

        var domainRule = contentType switch
        {
            ContentType.Mythology =>
                "Be respectful and dignified. Always include a sourceNote (e.g., BORI Critical Edition / KMG / clearly label folk traditions). Set traditionType to CanonicalText, FolkTradition, or Interpretation.",
            ContentType.Cricket =>
                "Use ONLY facts explicitly present in the provided verified sources. NEVER invent scores, wickets, overs, dates, venues, or player quotes. No match broadcast footage prompts — describe original stadium/editorial illustrations only. Set traditionType to NotApplicable.",
            ContentType.IndiaNews =>
                "Use ONLY facts explicitly present in the provided verified sources. Maintain neutral, factual journalism. NEVER invent quotes, numbers, policies, or statistics. Describe clean editorial visual illustrations only. Set traditionType to NotApplicable.",
            _ =>
                "Craft a compelling, uplifting 45-60 second short story with a clear opening hook, narrative turn, and memorable takeaway. Set traditionType to NotApplicable."
        };

        return $"{langRule} {domainRule} Respond ONLY with valid JSON (no markdown fences, no commentary).";
    }

    public static string BuildPlanUserPrompt(ScriptPlanRequest request)
    {
        var sourceHint = string.IsNullOrWhiteSpace(request.SourceHint)
            ? "(none provided)"
            : request.SourceHint.Trim();

        return $$"""
            Plan a {{request.PartCount}}-part vertical short-video series.
            Topic: {{request.Topic}}
            ContentType: {{request.ContentType}}
            Language: {{request.Language}}
            SourceHint: {{sourceHint}}

            Return strict JSON array:
            [
              {
                "partNumber": 1,
                "workingTitle": "...",
                "summary": "...",
                "suggestedSourceNote": "...",
                "traditionType": "CanonicalText|FolkTradition|Interpretation|NotApplicable"
              }
            ]
            """;
    }

    public static string BuildDraftUserPrompt(ScriptDraftRequest request)
    {
        var sourcesBlock = request.VerifiedSources is { Count: > 0 }
            ? string.Join("\n", request.VerifiedSources.Select((s, i) => $"{i + 1}. {s}"))
            : "(none provided)";

        var visualStyle = request.ContentType switch
        {
            ContentType.Mythology => "painterly traditional Indian epic illustration, dignified, warm dramatic lighting, no text",
            ContentType.Cricket => "original stylized cricket editorial illustration, dynamic lighting, NO real broadcast footage, NO logos/watermarks, no text",
            ContentType.IndiaNews => "clean modern Indian editorial infographic/illustration, neutral documentary mood, NO copyrighted photos, no text",
            _ => "cinematic warm stylized vertical illustration, expressive mood, no text"
        };

        return $$"""
            Write Part {{request.PartNumber}} of {{request.TotalParts}} for a {{request.TargetDurationSec}}-second vertical short video.
            Topic: {{request.Topic}}
            WorkingTitle: {{request.WorkingTitle}}
            PartSummary: {{request.PartSummary}}
            ContentType: {{request.ContentType}}
            Language: {{request.Language}}
            VisualStyleGuideline: {{visualStyle}}
            VerifiedSources:
            {{sourcesBlock}}

            Return strict JSON object:
            {
              "hookText": "...",
              "storyText": "...",
              "teaserOrLessonText": "...",
              "captionTitle": "...",
              "captionDescription": "...",
              "hashtags": ["#Tag1", "#Tag2", "#Tag3", "#Tag4", "#Tag5"],
              "sourceNote": "...",
              "traditionType": "CanonicalText|FolkTradition|Interpretation|NotApplicable",
              "scenes": [
                {
                  "sceneIndex": 1,
                  "narrationSegment": "...",
                  "imagePrompt": "...",
                  "motionPreset": "ZoomIn|ZoomOut|PanUp|PanDown|PanLeft|PanRight|Static"
                }
              ]
            }
            """;
    }

    public static IReadOnlyList<string> BuildDefaultHashtags(string topic, ContentType contentType, ContentLanguage language)
    {
        var tags = new List<string>();

        switch (contentType)
        {
            case ContentType.Mythology:
                tags.AddRange(language == ContentLanguage.Hindi
                    ? ["#Mahabharata", "#HindiStories", "#Dharma", "#LifeLessons"]
                    : ["#Mahabharata", "#IndianMythology", "#Dharma", "#Wisdom"]);
                break;
            case ContentType.Cricket:
                tags.AddRange(language == ContentLanguage.Hindi
                    ? ["#Cricket", "#CricketHindi", "#IndianCricket", "#CricketFacts"]
                    : ["#Cricket", "#IndianCricket", "#CricketStories", "#CricketAnalysis"]);
                break;
            case ContentType.IndiaNews:
                tags.AddRange(language == ContentLanguage.Hindi
                    ? ["#IndiaNews", "#HindiNews", "#IndiaUpdates", "#Explainer"]
                    : ["#IndiaNews", "#India", "#CurrentAffairs", "#Explainer"]);
                break;
            default:
                tags.AddRange(language == ContentLanguage.Hindi
                    ? ["#HindiStories", "#Storytime", "#Inspiration", "#LifeLessons"]
                    : ["#Storytime", "#ShortStory", "#Inspiration", "#LifeLessons"]);
                break;
        }

        // Add one topic-derived hashtag (ASCII letters/digits only for clean social compatibility).
        var topicSlug = BuildTopicHashtag(topic);
        if (!string.IsNullOrEmpty(topicSlug) && !tags.Contains(topicSlug, StringComparer.OrdinalIgnoreCase))
            tags.Insert(0, topicSlug);

        tags.Add("#Shorts");
        return tags.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
    }

    public static string? BuildTopicHashtag(string topic)
    {
        var cleaned = NonAlnumRegex().Replace(topic, " ").Trim();
        if (string.IsNullOrEmpty(cleaned))
            return null;

        var parts = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(2)
            .Select(p => char.ToUpperInvariant(p[0]) + (p.Length > 1 ? p[1..].ToLowerInvariant() : ""));

        var joined = string.Concat(parts);
        return joined.Length >= 3 ? $"#{joined}" : null;
    }

    public static IReadOnlyList<PlannedPart> ParsePlanJson(string? raw, ScriptPlanRequest request)
    {
        var json = ExtractJsonSlice(raw, '[', ']');
        if (json is not null)
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<PlannedPart>();
            var idx = 1;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var partNum = el.TryGetProperty("partNumber", out var pn) && pn.TryGetInt32(out var v) ? v : idx;
                var title = el.TryGetProperty("workingTitle", out var wt) ? wt.GetString() ?? $"{request.Topic} — Part {partNum}" : $"{request.Topic} — Part {partNum}";
                var summary = el.TryGetProperty("summary", out var sm) ? sm.GetString() ?? "" : "";
                var source = el.TryGetProperty("suggestedSourceNote", out var sn) ? sn.GetString() : request.SourceHint;
                var ttStr = el.TryGetProperty("traditionType", out var tt) ? tt.GetString() : null;
                var tradition = request.ContentType == ContentType.Mythology
                    ? (Enum.TryParse<TraditionType>(ttStr, true, out var parsed) && parsed != TraditionType.NotApplicable ? parsed : TraditionType.CanonicalText)
                    : TraditionType.NotApplicable;

                list.Add(new PlannedPart(partNum, title, summary, source, tradition));
                idx++;
            }

            if (list.Count > 0)
                return list.Take(request.PartCount).ToList();
        }

        throw new InvalidOperationException("AI provider returned invalid series plan JSON.");
    }

    public static GeneratedScriptResult ParseDraftJson(
        string? raw,
        ScriptDraftRequest request,
        string providerName,
        string modelName,
        int inputTokens,
        int outputTokens,
        decimal estimatedCostUsd)
    {
        var json = ExtractJsonSlice(raw, '{', '}');
        if (json is null)
            throw new InvalidOperationException($"Provider '{providerName}' did not return valid script JSON.");

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var hook = root.TryGetProperty("hookText", out var h) ? h.GetString() ?? "" : "";
        var story = root.TryGetProperty("storyText", out var st) ? st.GetString() ?? "" : "";
        var closing = root.TryGetProperty("teaserOrLessonText", out var cl) ? cl.GetString() ?? "" : "";
        var title = root.TryGetProperty("captionTitle", out var ti) ? ti.GetString() ?? request.WorkingTitle : request.WorkingTitle;
        var desc = root.TryGetProperty("captionDescription", out var de) ? de.GetString() ?? "" : "";

        var hashtags = root.TryGetProperty("hashtags", out var ht) && ht.ValueKind == JsonValueKind.Array
            ? ht.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
            : BuildDefaultHashtags(request.Topic, request.ContentType, request.Language).ToList();

        var sourceNote = root.TryGetProperty("sourceNote", out var sn) ? sn.GetString() : null;
        if (request.ContentType is ContentType.Cricket or ContentType.IndiaNews &&
            string.IsNullOrWhiteSpace(sourceNote) && request.VerifiedSources is { Count: > 0 })
        {
            sourceNote = $"Verified sources: {string.Join(" | ", request.VerifiedSources)}";
        }

        var ttStr = root.TryGetProperty("traditionType", out var tt) ? tt.GetString() : null;
        var tradition = request.ContentType == ContentType.Mythology
            ? (Enum.TryParse<TraditionType>(ttStr, true, out var parsed) && parsed != TraditionType.NotApplicable ? parsed : TraditionType.CanonicalText)
            : TraditionType.NotApplicable;

        var scenes = new List<GeneratedSceneSpec>();
        if (root.TryGetProperty("scenes", out var scArr) && scArr.ValueKind == JsonValueKind.Array)
        {
            var idx = 1;
            foreach (var sc in scArr.EnumerateArray())
            {
                var scIdx = sc.TryGetProperty("sceneIndex", out var si) && si.TryGetInt32(out var siv) ? siv : idx;
                var seg = sc.TryGetProperty("narrationSegment", out var ns) ? ns.GetString() ?? "" : "";
                var prompt = sc.TryGetProperty("imagePrompt", out var ip) ? ip.GetString() ?? "" : "";
                var mpStr = sc.TryGetProperty("motionPreset", out var mp) ? mp.GetString() : "ZoomIn";
                var motion = Enum.TryParse<MotionPreset>(mpStr, true, out var mpv) ? mpv : MotionPreset.ZoomIn;
                if (!string.IsNullOrWhiteSpace(prompt))
                    scenes.Add(new GeneratedSceneSpec(scIdx, seg, prompt, motion));
                idx++;
            }
        }

        if (string.IsNullOrWhiteSpace(hook) || string.IsNullOrWhiteSpace(story))
            throw new InvalidOperationException($"Provider '{providerName}' returned an incomplete script (missing hook or story body).");

        if (scenes.Count == 0)
        {
            scenes.Add(new GeneratedSceneSpec(1, hook, $"Original vertical 9:16 editorial visual for {request.Topic}, no text", MotionPreset.ZoomIn));
            scenes.Add(new GeneratedSceneSpec(2, closing, $"Closing vertical 9:16 visual for {request.Topic}, no text", MotionPreset.ZoomOut));
        }

        return new GeneratedScriptResult(
            hook, story, closing, title, desc, hashtags, sourceNote, tradition, scenes,
            providerName, modelName, inputTokens, outputTokens, estimatedCostUsd);
    }

    private static string? ExtractJsonSlice(string? raw, char openChar, char closeChar)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var start = raw.IndexOf(openChar);
        var end = raw.LastIndexOf(closeChar);
        if (start < 0 || end <= start) return null;
        return raw[start..(end + 1)];
    }

    [GeneratedRegex("[^a-zA-Z0-9]+")]
    private static partial Regex NonAlnumRegex();
}
