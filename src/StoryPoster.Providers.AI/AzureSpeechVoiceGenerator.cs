using System.Net.Http.Headers;
using System.Security;
using System.Text;
using Microsoft.Extensions.Configuration;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Azure AI Speech Neural TTS REST client with strong Indian English &amp; Hindi voices.
/// Reads credentials strictly from "AiProviders:AzureSpeech:Key" and "AiProviders:AzureSpeech:Region".
/// Free tier: 500K chars/month; standard pay-as-you-go: $15 / 1M chars.
/// </summary>
public sealed class AzureSpeechVoiceGenerator(HttpClient httpClient, IConfiguration configuration) : IVoiceGenerator
{
    public string ProviderName => "AzureSpeech";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Region);

    private string? ApiKey => configuration["AiProviders:AzureSpeech:Key"];
    private string? Region => configuration["AiProviders:AzureSpeech:Region"];

    public async Task<GeneratedVoiceResult> GenerateAsync(
        VoiceGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException(
                "Azure Speech is not configured. Set 'AiProviders:AzureSpeech:Key' and 'AiProviders:AzureSpeech:Region' via User Secrets.");

        var isHindi = request.Language == ContentLanguage.Hindi;
        var locale = isHindi ? "hi-IN" : "en-IN";
        var voiceName = string.IsNullOrWhiteSpace(request.VoiceId)
            ? (isHindi ? "hi-IN-MadhurNeural" : "en-IN-PrabhatNeural")
            : request.VoiceId.Trim();

        var ratePercent = (int)Math.Round((request.SpeakingRate - 1.0) * 100);
        var rateAttr = ratePercent == 0 ? "0%" : $"{(ratePercent > 0 ? "+" : "")}{ratePercent}%";

        var ssml = $"""
            <speak version="1.0" xml:lang="{locale}">
              <voice name="{SecurityElement.Escape(voiceName)}">
                <prosody rate="{rateAttr}">{SecurityElement.Escape(request.Text)}</prosody>
              </voice>
            </speak>
            """;

        var endpoint = $"https://{Region!.Trim()}.tts.speech.microsoft.com/cognitiveservices/v1";
        using var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml")
        };
        httpReq.Headers.Add("Ocp-Apim-Subscription-Key", ApiKey);
        httpReq.Headers.Add("X-Microsoft-OutputFormat", "audio-48khz-192kbitrate-mono-mp3");
        httpReq.Headers.UserAgent.Add(new ProductInfoHeaderValue("StoryPoster", "1.0"));

        using var httpResp = await httpClient.SendAsync(httpReq, cancellationToken);
        if (!httpResp.IsSuccessStatusCode)
        {
            var err = await httpResp.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Azure Speech error ({(int)httpResp.StatusCode}): {err}");
        }

        var audioBytes = await httpResp.Content.ReadAsByteArrayAsync(cancellationToken);
        var charCount = request.Text.Length;
        // Conservative standard Neural pricing ($15 / 1M chars).
        var estimatedCostUsd = Math.Round(charCount * 15.0m / 1_000_000m, 6);
        // Approximate duration (~15 chars/sec) until FFprobe measures exact duration in Phase 4.
        var estDurationMs = (int)Math.Round(Math.Max(1.0, charCount / 15.0 / Math.Max(0.5, request.SpeakingRate)) * 1000);

        return new GeneratedVoiceResult(
            audioBytes,
            "audio/mpeg",
            estDurationMs,
            ProviderName,
            voiceName,
            charCount,
            estimatedCostUsd);
    }
}
