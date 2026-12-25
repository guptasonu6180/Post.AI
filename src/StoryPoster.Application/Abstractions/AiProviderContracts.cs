using StoryPoster.Domain.Enums;

namespace StoryPoster.Application.Abstractions;

public sealed record ScriptPlanRequest(
    string Topic,
    ContentType ContentType,
    ContentLanguage Language,
    int PartCount,
    string? SourceHint = null);

public sealed record PlannedPart(
    int PartNumber,
    string WorkingTitle,
    string Summary,
    string? SuggestedSourceNote,
    TraditionType TraditionType);

public sealed record ScriptDraftRequest(
    string Topic,
    ContentType ContentType,
    ContentLanguage Language,
    int PartNumber,
    int TotalParts,
    string WorkingTitle,
    string PartSummary,
    int TargetDurationSec,
    IReadOnlyList<string>? VerifiedSources = null);

public sealed record GeneratedSceneSpec(
    int SceneIndex,
    string NarrationSegment,
    string ImagePrompt,
    MotionPreset MotionPreset);

public sealed record GeneratedScriptResult(
    string HookText,
    string StoryText,
    string TeaserOrLessonText,
    string CaptionTitle,
    string CaptionDescription,
    IReadOnlyList<string> Hashtags,
    string? SourceNote,
    TraditionType TraditionType,
    IReadOnlyList<GeneratedSceneSpec> Scenes,
    string ProviderName,
    string ModelName,
    int InputTokens,
    int OutputTokens,
    decimal EstimatedCostUsd);

public interface IScriptGenerator
{
    string ProviderName { get; }
    Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(ScriptPlanRequest request, CancellationToken cancellationToken = default);
    Task<GeneratedScriptResult> GenerateScriptAsync(ScriptDraftRequest request, CancellationToken cancellationToken = default);
}

public sealed record VoiceGenerationRequest(
    string Text,
    ContentLanguage Language,
    string? VoiceId,
    double SpeakingRate = 1.0);

public sealed record GeneratedVoiceResult(
    byte[] AudioBytes,
    string ContentType,
    int DurationMs,
    string ProviderName,
    string ModelName,
    int CharacterCount,
    decimal EstimatedCostUsd);

public interface IVoiceGenerator
{
    string ProviderName { get; }
    Task<GeneratedVoiceResult> GenerateAsync(VoiceGenerationRequest request, CancellationToken cancellationToken = default);
}

public sealed record ImageGenerationRequest(
    string Prompt,
    string? StylePrompt,
    int Width = 1080,
    int Height = 1920);

public sealed record GeneratedImageResult(
    byte[] ImageBytes,
    string ContentType,
    string ProviderName,
    string ModelName,
    decimal EstimatedCostUsd);

public interface IImageGenerator
{
    string ProviderName { get; }
    Task<GeneratedImageResult> GenerateAsync(ImageGenerationRequest request, CancellationToken cancellationToken = default);
}

public sealed record SourceCitation(
    string Title,
    string Url,
    string? Publisher,
    DateTimeOffset? PublishedAtUtc,
    string? ExcerptNote);

public interface ISourceResearcher
{
    string ProviderName { get; }
    Task<IReadOnlyList<SourceCitation>> SearchAsync(
        string query,
        ContentType contentType,
        int maxResults = 5,
        CancellationToken cancellationToken = default);
}
