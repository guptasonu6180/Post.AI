using System.Text.Json;
using StoryPoster.Agent;

namespace StoryPoster.Providers.AI;

public sealed class MockAgentChatClient : IAgentChatClient
{
    public string ProviderName => "Mock";
    public bool IsConfigured => true;
    public string DefaultModel => "mock-manager-v1";

    public Task<AgentChatResponse> CompleteAsync(
        AgentChatRequest request,
        CancellationToken cancellationToken = default)
    {
        // Deterministic two-turn simulation: if we haven't called any tool yet, pick a safe tool based on keywords.
        var alreadyCalledTool = request.Messages.Any(m => m.Role == AgentMessageRole.Tool);
        if (!alreadyCalledTool)
        {
            var lastUser = request.Messages.LastOrDefault(m => m.Role == AgentMessageRole.User)?.Content ?? "";
            var lower = lastUser.ToLowerInvariant();

            if (lower.Contains("status") || lower.Contains("publish"))
            {
                return Task.FromResult(CallTool(AgentToolNames.CheckPublishingStatus, "{}"));
            }

            if (lower.Contains("retry"))
            {
                return Task.FromResult(CallTool(AgentToolNames.RetryFailures, "{}"));
            }

            if (lower.Contains("schedule"))
            {
                return Task.FromResult(CallTool(AgentToolNames.ScheduleApproved, "{}"));
            }

            if (lower.Contains("analytics") || lower.Contains("stats") || lower.Contains("report"))
            {
                return Task.FromResult(CallTool(AgentToolNames.ReadAnalytics, "{}"));
            }

            if (lower.Contains("video") || lower.Contains("voice") || lower.Contains("image") || lower.Contains("asset"))
            {
                return Task.FromResult(CallTool(AgentToolNames.CreateVideos, "{}"));
            }

            if (lower.Contains("queue") || lower.Contains("review"))
            {
                return Task.FromResult(CallTool(AgentToolNames.FillApprovalQueue, "{}"));
            }

            if (lower.Contains("plan") || lower.Contains("mahabharata") || lower.Contains("series"))
            {
                var topic = lastUser.Length > 80 ? lastUser[..80] : lastUser;
                var args = JsonSerializer.Serialize(new
                {
                    topic = string.IsNullOrWhiteSpace(topic) ? "Vidura's Counsel" : topic,
                    contentType = lower.Contains("cricket") ? "Cricket" : lower.Contains("news") ? "IndiaNews" : "Mythology",
                    languageCode = lower.Contains("hindi") ? "hi-IN" : "en-IN",
                    partCount = 3
                });
                return Task.FromResult(CallTool(AgentToolNames.PlanSeries, args));
            }

            return Task.FromResult(CallTool(AgentToolNames.FillApprovalQueue, "{}"));
        }

        var lastTool = request.Messages.LastOrDefault(m => m.Role == AgentMessageRole.Tool);
        var summary = $"Mock AI Manager ran '{lastTool?.ToolName}' and received: {lastTool?.Content}. " +
                      "Switch to Claude or Gemini in Settings once your API key is configured in User Secrets.";

        return Task.FromResult(new AgentChatResponse(
            ProviderName,
            DefaultModel,
            summary,
            [],
            180,
            90,
            0m,
            "end_turn"));
    }

    private AgentChatResponse CallTool(string name, string argsJson) =>
        new(
            ProviderName,
            DefaultModel,
            null,
            [new AgentToolCall($"mock-{Guid.NewGuid():N}", name, argsJson)],
            120,
            40,
            0m,
            "tool_use");
}
