using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Real IScriptGenerator backed by any configured IAgentChatClient (Claude, Gemini, etc.).
/// Enforces verified-source grounding for Cricket &amp; India News and never falls back to Mock.
/// </summary>
public sealed class ChatClientScriptGenerator(
    IAgentChatClient chatClient,
    string? modelOverride = null) : IScriptGenerator
{
    public string ProviderName => chatClient.ProviderName;
    public bool IsConfigured => chatClient.IsConfigured;
    public string DefaultModel => string.IsNullOrWhiteSpace(modelOverride) ? chatClient.DefaultModel : modelOverride;

    public async Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(
        ScriptPlanRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!chatClient.IsConfigured)
            throw new InvalidOperationException(
                $"Script provider '{chatClient.ProviderName}' is not configured. Configure its API key via User Secrets or switch provider in Settings.");

        var resp = await chatClient.CompleteAsync(
            new AgentChatRequest(
                ScriptPromptBuilder.BuildSystemPrompt(request.ContentType, request.Language),
                [new AgentMessage(AgentMessageRole.User, ScriptPromptBuilder.BuildPlanUserPrompt(request))],
                [],
                DefaultModel,
                1600),
            cancellationToken);

        return ScriptPromptBuilder.ParsePlanJson(resp.Text, request);
    }

    public async Task<GeneratedScriptResult> GenerateScriptAsync(
        ScriptDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!chatClient.IsConfigured)
            throw new InvalidOperationException(
                $"Script provider '{chatClient.ProviderName}' is not configured. Configure its API key via User Secrets or switch provider in Settings.");

        // Hard rule: Cricket & India News scripts may ONLY be drafted from verified sources.
        ScriptPromptBuilder.EnsureVerifiedSourcesIfRequired(request.ContentType, request.VerifiedSources);

        var resp = await chatClient.CompleteAsync(
            new AgentChatRequest(
                ScriptPromptBuilder.BuildSystemPrompt(request.ContentType, request.Language),
                [new AgentMessage(AgentMessageRole.User, ScriptPromptBuilder.BuildDraftUserPrompt(request))],
                [],
                DefaultModel,
                2000),
            cancellationToken);

        return ScriptPromptBuilder.ParseDraftJson(
            resp.Text,
            request,
            resp.ProviderName,
            resp.ModelName,
            resp.InputTokens,
            resp.OutputTokens,
            resp.EstimatedCostUsd);
    }
}

public sealed class ClaudeScriptGenerator(AnthropicClaudeChatClient claude) : IScriptGenerator
{
    private readonly ChatClientScriptGenerator _inner = new(claude);
    public string ProviderName => "Claude";
    public Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(ScriptPlanRequest request, CancellationToken ct = default) => _inner.PlanSeriesAsync(request, ct);
    public Task<GeneratedScriptResult> GenerateScriptAsync(ScriptDraftRequest request, CancellationToken ct = default) => _inner.GenerateScriptAsync(request, ct);
}

public sealed class GeminiScriptGenerator(GoogleGeminiChatClient gemini) : IScriptGenerator
{
    private readonly ChatClientScriptGenerator _inner = new(gemini);
    public string ProviderName => "Gemini";
    public Task<IReadOnlyList<PlannedPart>> PlanSeriesAsync(ScriptPlanRequest request, CancellationToken ct = default) => _inner.PlanSeriesAsync(request, ct);
    public Task<GeneratedScriptResult> GenerateScriptAsync(ScriptDraftRequest request, CancellationToken ct = default) => _inner.GenerateScriptAsync(request, ct);
}
