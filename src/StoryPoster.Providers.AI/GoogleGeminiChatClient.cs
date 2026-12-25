using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryPoster.Agent;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Google Gemini generateContent API client with function calling support.
/// Reads API key strictly from configuration key "AiProviders:Gemini:ApiKey" (User Secrets / Env Var).
/// </summary>
public sealed class GoogleGeminiChatClient(HttpClient httpClient, IConfiguration configuration) : IAgentChatClient
{
    public string ProviderName => "Gemini";
    public string DefaultModel => configuration["AiProviders:Gemini:Model"] ?? "gemini-2.5-flash";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    private string? ApiKey => configuration["AiProviders:Gemini:ApiKey"];

    public async Task<AgentChatResponse> CompleteAsync(
        AgentChatRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Gemini API key is missing. Set 'AiProviders:Gemini:ApiKey' via dotnet user-secrets or environment variable.");

        var model = string.IsNullOrWhiteSpace(request.ModelOverride) ? DefaultModel : request.ModelOverride;

        var contents = new List<object>();
        foreach (var msg in request.Messages)
        {
            if (msg.Role == AgentMessageRole.User)
            {
                contents.Add(new { role = "user", parts = new[] { new { text = msg.Content ?? string.Empty } } });
            }
            else if (msg.Role == AgentMessageRole.Assistant)
            {
                var parts = new List<object>();
                if (!string.IsNullOrEmpty(msg.Content))
                    parts.Add(new { text = msg.Content });
                if (msg.ToolCalls is not null)
                {
                    foreach (var tc in msg.ToolCalls)
                    {
                        using var argsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson);
                        parts.Add(new
                        {
                            functionCall = new
                            {
                                name = tc.Name,
                                args = argsDoc.RootElement.Clone()
                            }
                        });
                    }
                }
                contents.Add(new { role = "model", parts });
            }
            else if (msg.Role == AgentMessageRole.Tool)
            {
                using var resDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(msg.Content) ? "{}" : msg.Content);
                contents.Add(new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new
                        {
                            functionResponse = new
                            {
                                name = msg.ToolName ?? "tool",
                                response = resDoc.RootElement.Clone()
                            }
                        }
                    }
                });
            }
        }

        var declarations = request.Tools.Select(t =>
        {
            using var schemaDoc = JsonDocument.Parse(t.ParametersJsonSchema);
            return new
            {
                name = t.Name,
                description = t.Description,
                parameters = schemaDoc.RootElement.Clone()
            };
        }).ToList();

        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = request.SystemPrompt } } },
            contents,
            tools = new[] { new { functionDeclarations = declarations } },
            generationConfig = new { maxOutputTokens = request.MaxOutputTokens }
        };

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(ApiKey!)}";
        using var httpResp = await httpClient.PostAsJsonAsync(url, payload, cancellationToken);
        var body = await httpResp.Content.ReadAsStringAsync(cancellationToken);
        if (!httpResp.IsSuccessStatusCode)
            throw new HttpRequestException($"Gemini API error ({(int)httpResp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        string? text = null;
        var calls = new List<AgentToolCall>();

        if (root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
        {
            var cand = candidates[0];
            if (cand.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
            {
                foreach (var p in parts.EnumerateArray())
                {
                    if (p.TryGetProperty("text", out var tProp))
                    {
                        text = string.IsNullOrEmpty(text) ? tProp.GetString() : $"{text}\n{tProp.GetString()}";
                    }
                    else if (p.TryGetProperty("functionCall", out var fc))
                    {
                        var fnName = fc.GetProperty("name").GetString() ?? string.Empty;
                        var fnArgs = fc.TryGetProperty("args", out var a) ? a.GetRawText() : "{}";
                        calls.Add(new AgentToolCall($"gem-{Guid.NewGuid():N}", fnName, fnArgs));
                    }
                }
            }
        }

        var inTokens = root.TryGetProperty("usageMetadata", out var um) && um.TryGetProperty("promptTokenCount", out var it) ? it.GetInt32() : 0;
        var outTokens = root.TryGetProperty("usageMetadata", out var um2) && um2.TryGetProperty("candidatesTokenCount", out var ot) ? ot.GetInt32() : 0;

        var isPro = model.Contains("pro", StringComparison.OrdinalIgnoreCase);
        var cost = isPro
            ? (inTokens * 2.00m + outTokens * 12.00m) / 1_000_000m
            : (inTokens * 0.75m + outTokens * 3.75m) / 1_000_000m;

        return new AgentChatResponse(ProviderName, model, text, calls, inTokens, outTokens, Math.Round(cost, 6));
    }
}
