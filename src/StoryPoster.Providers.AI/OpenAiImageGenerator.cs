using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Providers.AI;

/// <summary>
/// OpenAI Images API client (vertical portrait generation).
/// Reads API key strictly from "AiProviders:OpenAI:ApiKey" (User Secrets / Env Var).
/// </summary>
public sealed class OpenAiImageGenerator(HttpClient httpClient, IConfiguration configuration) : IImageGenerator
{
    public string ProviderName => "OpenAI";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    private string? ApiKey => configuration["AiProviders:OpenAI:ApiKey"];
    private string Model => configuration["AiProviders:OpenAI:ImageModel"] ?? "gpt-image-1";

    public async Task<GeneratedImageResult> GenerateAsync(
        ImageGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException(
                "OpenAI Image API key is missing. Set 'AiProviders:OpenAI:ApiKey' via dotnet user-secrets or environment variable.");

        var fullPrompt = string.IsNullOrWhiteSpace(request.StylePrompt)
            ? request.Prompt
            : $"{request.Prompt}. Visual style: {request.StylePrompt}";

        var payload = new
        {
            model = Model,
            prompt = fullPrompt,
            size = "1024x1536",
            quality = "medium",
            n = 1
        };

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/images/generations")
        {
            Content = JsonContent.Create(payload)
        };
        httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

        using var httpResp = await httpClient.SendAsync(httpReq, cancellationToken);
        var body = await httpResp.Content.ReadAsStringAsync(cancellationToken);
        if (!httpResp.IsSuccessStatusCode)
            throw new HttpRequestException($"OpenAI Images error ({(int)httpResp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var first = doc.RootElement.GetProperty("data")[0];

        byte[] imageBytes;
        if (first.TryGetProperty("b64_json", out var b64))
        {
            imageBytes = Convert.FromBase64String(b64.GetString()!);
        }
        else if (first.TryGetProperty("url", out var urlProp))
        {
            imageBytes = await httpClient.GetByteArrayAsync(urlProp.GetString()!, cancellationToken);
        }
        else
        {
            throw new InvalidOperationException("OpenAI Images response did not contain image data.");
        }

        // Conservative estimate for medium portrait image tier (~$0.04/image).
        return new GeneratedImageResult(
            imageBytes,
            "image/png",
            ProviderName,
            Model,
            0.04m);
    }
}
