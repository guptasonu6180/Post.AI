using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryPoster.Agent;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Anthropic Claude Messages API client with tool use support.
/// Reads API key strictly from configuration key "AiProviders:Anthropic:ApiKey" (User Secrets / Env Var).
/// </summary>
public sealed class AnthropicClaudeChatClient(HttpClient httpClient, IConfiguration configuration) : IAgentChatClient
{
    public string ProviderName => "Claude";
    public string DefaultModel => configuration["AiProviders:Anthropic:Model"] ?? "claude-haiku-4-5";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    private string? ApiKey => configuration["AiProviders:Anthropic:ApiKey"];

    public async Task<AgentChatResponse> CompleteAsync(
        AgentChatRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Claude API key is missing. Set 'AiProviders:Anthropic:ApiKey' via dotnet user-secrets or environment variable.");

        var model = string.IsNullOrWhiteSpace(request.ModelOverride) ? DefaultModel : request.ModelOverride;

        var anthropicMessages = new List<object>();
        foreach (var msg in request.Messages)
        {
            if (msg.Role == AgentMessageRole.User)
            {
                anthropicMessages.Add(new { role = "user", content = msg.Content ?? string.Empty });
            }
            else if (msg.Role == AgentMessageRole.Assistant)
            {
                var blocks = new List<object>();
                if (!string.IsNullOrEmpty(msg.Content))
                    blocks.Add(new { type = "text", text = msg.Content });
                if (msg.ToolCalls is not null)
                {
                    foreach (var tc in msg.ToolCalls)
                    {
                        using var inputDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson);
                        blocks.Add(new
                        {
                            type = "tool_use",
                            id = tc.Id,
                            name = tc.Name,
                            input = inputDoc.RootElement.Clone()
                        });
                    }
                }
                anthropicMessages.Add(new { role = "assistant", content = blocks });
            }
            else if (msg.Role == AgentMessageRole.Tool)
            {
                anthropicMessages.Add(new
                {
                    role = "user",
                    content = new object[]
                    {
                        new
                        {
                            type = "tool_result",
                            tool_use_id = msg.ToolCallId ?? "unknown",
                            content = msg.Content ?? "{}"
                        }
                    }
                });
            }
        }

        var tools = request.Tools.Select(t =>
        {
            using var schemaDoc = JsonDocument.Parse(t.ParametersJsonSchema);
            return new
            {
                name = t.Name,
                description = t.Description,
                input_schema = schemaDoc.RootElement.Clone()
            };
        }).ToList();

        var payload = new
        {
            model,
            max_tokens = request.MaxOutputTokens,
            system = request.SystemPrompt,
            messages = anthropicMessages,
            tools
        };

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
        {
            Content = JsonContent.Create(payload)
        };
        httpReq.Headers.Add("x-api-key", ApiKey);
        httpReq.Headers.Add("anthropic-version", "2023-06-01");

        using var httpResp = await httpClient.SendAsync(httpReq, cancellationToken);
        var body = await httpResp.Content.ReadAsStringAsync(cancellationToken);
        if (!httpResp.IsSuccessStatusCode)
            throw new HttpRequestException($"Claude API error ({(int)httpResp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        string? text = null;
        var calls = new List<AgentToolCall>();

        if (root.TryGetProperty("content", out var contentArr))
        {
            foreach (var block in contentArr.EnumerateArray())
            {
                var type = block.GetProperty("type").GetString();
                if (type == "text")
                {
                    text = string.IsNullOrEmpty(text)
                        ? block.GetProperty("text").GetString()
                        : $"{text}\n{block.GetProperty("text").GetString()}";
                }
                else if (type == "tool_use")
                {
                    calls.Add(new AgentToolCall(
                        block.GetProperty("id").GetString() ?? Guid.NewGuid().ToString("N"),
                        block.GetProperty("name").GetString() ?? string.Empty,
                        block.GetProperty("input").GetRawText()));
                }
            }
        }

        var inTokens = root.TryGetProperty("usage", out var u) && u.TryGetProperty("input_tokens", out var it) ? it.GetInt32() : 0;
        var outTokens = root.TryGetProperty("usage", out var u2) && u2.TryGetProperty("output_tokens", out var ot) ? ot.GetInt32() : 0;
        var stopReason = root.TryGetProperty("stop_reason", out var sr) ? sr.GetString() : null;

        // Conservative cost estimator (configurable pricing tiers later).
        var isSonnet = model.Contains("sonnet", StringComparison.OrdinalIgnoreCase);
        var cost = isSonnet
            ? (inTokens * 2.00m + outTokens * 10.00m) / 1_000_000m
            : (inTokens * 0.25m + outTokens * 1.25m) / 1_000_000m;

        return new AgentChatResponse(ProviderName, model, text, calls, inTokens, outTokens, Math.Round(cost, 6), stopReason);
    }
}
