using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Infrastructure.Storage;

/// <summary>
/// Wraps LocalMediaStorage with optional Cloudflare R2 S3-compatible upload + AWS SigV4 presigned GET URLs
/// (zero external SDK bloat). Used when publishing to Instagram Reels, which requires a public HTTPS URL.
/// Configure via User Secrets: Storage:R2:AccountId, BucketName, AccessKeyId, SecretAccessKey.
/// </summary>
public sealed class CloudflareR2MediaStorage(
    LocalMediaStorage local,
    HttpClient httpClient,
    IConfiguration configuration) : IMediaStorage
{
    private string? AccountId => configuration["Storage:R2:AccountId"];
    private string? BucketName => configuration["Storage:R2:BucketName"];
    private string? AccessKeyId => configuration["Storage:R2:AccessKeyId"];
    private string? SecretAccessKey => configuration["Storage:R2:SecretAccessKey"];

    public bool IsR2Configured =>
        !string.IsNullOrWhiteSpace(AccountId) &&
        !string.IsNullOrWhiteSpace(BucketName) &&
        !string.IsNullOrWhiteSpace(AccessKeyId) &&
        !string.IsNullOrWhiteSpace(SecretAccessKey);

    public Task<string> SaveAsync(string storageKey, Stream content, string contentType, CancellationToken cancellationToken = default) =>
        local.SaveAsync(storageKey, content, contentType, cancellationToken);

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
        local.OpenReadAsync(storageKey, cancellationToken);

    public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default) =>
        local.ExistsAsync(storageKey, cancellationToken);

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) =>
        local.DeleteAsync(storageKey, cancellationToken);

    public string? TryGetLocalPath(string storageKey) =>
        local.TryGetLocalPath(storageKey);

    public async Task<(Uri Url, DateTimeOffset ExpiresAtUtc)?> GetTemporaryPublicUrlAsync(
        string storageKey,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        if (!IsR2Configured)
            return null;

        var localPath = local.TryGetLocalPath(storageKey);
        if (string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
            return null;

        var objectKey = $"publish-temp/{storageKey.TrimStart('/')}";
        var contentType = localPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            ? "video/mp4"
            : "application/octet-stream";

        await UploadObjectSigV4Async(objectKey, localPath, contentType, cancellationToken);

        var clampedTtl = TimeSpan.FromSeconds(Math.Clamp((int)ttl.TotalSeconds, 60, 86400));
        var presigned = CreatePresignedGetUrl(
            AccountId!,
            BucketName!,
            AccessKeyId!,
            SecretAccessKey!,
            objectKey,
            DateTimeOffset.UtcNow,
            clampedTtl);

        return (presigned, DateTimeOffset.UtcNow.Add(clampedTtl));
    }

    private async Task UploadObjectSigV4Async(string objectKey, string localPath, string contentType, CancellationToken cancellationToken)
    {
        var host = $"{AccountId}.r2.cloudflarestorage.com";
        var encodedPath = "/" + BucketName + "/" + EncodeObjectKey(objectKey);
        var endpoint = $"https://{host}{encodedPath}";

        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        const string region = "auto";
        const string service = "s3";
        const string payloadHash = "UNSIGNED-PAYLOAD";

        var canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalRequest = $"PUT\n{encodedPath}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{dateStamp}/{region}/{service}/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(canonicalRequest)}";
        var signingKey = DeriveSigningKey(SecretAccessKey!, dateStamp, region, service);
        var signature = HmacHex(signingKey, stringToSign);
        var authHeader = $"AWS4-HMAC-SHA256 Credential={AccessKeyId}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}";

        await using var fs = File.OpenRead(localPath);
        using var req = new HttpRequestMessage(HttpMethod.Put, endpoint)
        {
            Content = new StreamContent(fs)
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        req.Content.Headers.ContentLength = fs.Length;
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("Authorization", authHeader);

        using var resp = await httpClient.SendAsync(req, cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Cloudflare R2 upload failed ({(int)resp.StatusCode}): {err}");
        }
    }

    public static Uri CreatePresignedGetUrl(
        string accountId,
        string bucketName,
        string accessKeyId,
        string secretAccessKey,
        string objectKey,
        DateTimeOffset nowUtc,
        TimeSpan ttl)
    {
        var host = $"{accountId}.r2.cloudflarestorage.com";
        var encodedPath = "/" + bucketName + "/" + EncodeObjectKey(objectKey);
        var amzDate = nowUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = nowUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var expires = Math.Clamp((int)ttl.TotalSeconds, 60, 604800);
        const string region = "auto";
        const string service = "s3";

        var scope = $"{dateStamp}/{region}/{service}/aws4_request";
        var credential = $"{accessKeyId}/{scope}";

        var queryPairs = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-Amz-Algorithm"] = "AWS4-HMAC-SHA256",
            ["X-Amz-Credential"] = credential,
            ["X-Amz-Date"] = amzDate,
            ["X-Amz-Expires"] = expires.ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host"
        };

        var canonicalQuery = string.Join("&", queryPairs.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

        var canonicalRequest = $"GET\n{encodedPath}\n{canonicalQuery}\nhost:{host}\n\nhost\nUNSIGNED-PAYLOAD";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(canonicalRequest)}";
        var signingKey = DeriveSigningKey(secretAccessKey, dateStamp, region, service);
        var signature = HmacHex(signingKey, stringToSign);

        return new Uri($"https://{host}{encodedPath}?{canonicalQuery}&X-Amz-Signature={signature}");
    }

    private static string EncodeObjectKey(string key) =>
        string.Join("/", key.TrimStart('/').Split('/').Select(Uri.EscapeDataString));

    private static string Sha256Hex(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static byte[] HmacSha256(byte[] key, string data) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    private static string HmacHex(byte[] key, string data) =>
        Convert.ToHexStringLower(HmacSha256(key, data));

    private static byte[] DeriveSigningKey(string secret, string dateStamp, string region, string service)
    {
        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secret), dateStamp);
        var kRegion = HmacSha256(kDate, region);
        var kService = HmacSha256(kRegion, service);
        return HmacSha256(kService, "aws4_request");
    }
}
