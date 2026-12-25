using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Pure-managed zero-cost image generator that emits valid RGB PNG files (vertical 9:16)
/// with deterministic palettes derived from the prompt so previews and FFmpeg work out of the box.
/// </summary>
public sealed class MockImageGenerator : IImageGenerator
{
    public string ProviderName => "Mock";

    public Task<GeneratedImageResult> GenerateAsync(
        ImageGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        var width = Math.Clamp(request.Width, 64, 1080);
        var height = Math.Clamp(request.Height, 64, 1920);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{request.Prompt}|{request.StylePrompt}"));
        var topR = (byte)(24 + (hash[0] % 80));
        var topG = (byte)(20 + (hash[1] % 60));
        var topB = (byte)(35 + (hash[2] % 90));

        var botR = (byte)(150 + (hash[3] % 90));
        var botG = (byte)(80 + (hash[4] % 90));
        var botB = (byte)(30 + (hash[5] % 70));

        var png = EncodeGradientPng(width, height, topR, topG, topB, botR, botG, botB, hash[6]);
        return Task.FromResult(new GeneratedImageResult(
            png,
            "image/png",
            ProviderName,
            "mock-gradient-png-v1",
            0m));
    }

    private static byte[] EncodeGradientPng(
        int width,
        int height,
        byte topR, byte topG, byte topB,
        byte botR, byte botG, byte botB,
        byte accentSeed)
    {
        var stride = 1 + width * 3; // filter byte + RGB
        var raw = new byte[stride * height];
        var cx = width / 2.0;
        var cy = height * (0.34 + (accentSeed % 20) / 100.0);
        var sunRadius = width * 0.22;

        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * stride;
            raw[rowOffset] = 0; // filter: None
            var t = (double)y / Math.Max(1, height - 1);
            var baseR = topR + (botR - topR) * t;
            var baseG = topG + (botG - topG) * t;
            var baseB = topB + (botB - topB) * t;

            var dy = y - cy;
            for (var x = 0; x < width; x++)
            {
                var dx = x - cx;
                var dist = Math.Sqrt(dx * dx + dy * dy);
                var glow = dist < sunRadius * 2.2
                    ? Math.Pow(Math.Max(0, 1.0 - dist / (sunRadius * 2.2)), 2.2)
                    : 0.0;

                var idx = rowOffset + 1 + x * 3;
                raw[idx] = (byte)Math.Clamp(baseR + glow * 95, 0, 255);
                raw[idx + 1] = (byte)Math.Clamp(baseG + glow * 72, 0, 255);
                raw[idx + 2] = (byte)Math.Clamp(baseB + glow * 26, 0, 255);
            }
        }

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }
            compressed = ms.ToArray();
        }

        using var outMs = new MemoryStream();
        // PNG signature
        outMs.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // color type: RGB
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(outMs, "IHDR"u8, ihdr);
        WriteChunk(outMs, "IDAT"u8, compressed);
        WriteChunk(outMs, "IEND"u8, []);
        return outMs.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        stream.Write(type);
        if (!data.IsEmpty)
            stream.Write(data);

        var crc = ComputeCrc32(type, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return crc;
    }
}
