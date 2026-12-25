using System.Buffers.Binary;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Deterministic zero-cost TTS provider that emits a valid 16-bit PCM WAV file
/// (gentle warm ambient tone cadence) so browser preview and FFmpeg work immediately without API keys.
/// </summary>
public sealed class MockVoiceGenerator : IVoiceGenerator
{
    public string ProviderName => "Mock";

    public Task<GeneratedVoiceResult> GenerateAsync(
        VoiceGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        var charCount = Math.Max(1, request.Text.Trim().Length);
        // Roughly ~15 characters/sec speaking pace; keep mock clip concise (3–12s) for fast testing.
        var seconds = Math.Clamp(charCount / 60.0 / Math.Max(0.5, request.SpeakingRate), 3.0, 12.0);
        const int sampleRate = 24000;
        const short channels = 1;
        const short bitsPerSample = 16;

        var sampleCount = (int)(sampleRate * seconds);
        var dataBytes = sampleCount * channels * (bitsPerSample / 8);
        var wav = new byte[44 + dataBytes];

        // RIFF header
        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataBytes);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        // fmt chunk
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * channels * (bitsPerSample / 8));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), channels * (bitsPerSample / 8));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        // data chunk
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), dataBytes);

        // Soft warm drone (low volume) so audio playback is audibly valid without being harsh.
        var baseFreq = request.Language == ContentLanguage.Hindi ? 220.0 : 246.94;
        for (var i = 0; i < sampleCount; i++)
        {
            var t = (double)i / sampleRate;
            var env = Math.Min(1.0, Math.Min(t * 4.0, (seconds - t) * 4.0));
            var sample = Math.Sin(2.0 * Math.PI * baseFreq * t) * 0.08 * env;
            var pcm = (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2, 2), pcm);
        }

        var durationMs = (int)Math.Round(seconds * 1000);
        return Task.FromResult(new GeneratedVoiceResult(
            wav,
            "audio/wav",
            durationMs,
            ProviderName,
            "mock-tts-pcm-v1",
            charCount,
            0m));
    }
}
