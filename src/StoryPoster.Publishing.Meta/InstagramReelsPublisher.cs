using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.Meta;

/// <summary>
/// Instagram Reels publisher via Meta Graph API.
/// Flow: Create container (with is_ai_generated flag) -> Poll status_code -> Publish.
/// Returns Processing while Meta transcodes asynchronously so worker threads are never blocked.
/// </summary>
public sealed class InstagramReelsPublisher(HttpClient httpClient, IConfiguration configuration) : ISocialPublisher
{
    public string PlatformKey => PlatformKeys.Instagram;
    private string GraphVersion => configuration["OAuth:Meta:GraphVersion"] ?? "v27.0";

    public PlatformCapabilities Capabilities { get; } = new(
        SupportsDirectUpload: false,
        RequiresPublicVideoUrl: true,
        SupportsAiDisclosureFlag: true,
        SupportsScheduledPublish: false,
        MaxTitleLength: 0,
        MaxCaptionLength: 2200,
        DailyPublishLimit: 100);

    public async Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken cancellationToken = default)
    {
        var igUserId = request.Credentials.ExternalAccountId;
        var token = request.Credentials.AccessToken;
        var containerId = request.ExistingExternalContainerId;

        // Step 1: Create Reels media container (only if we don't already have one from a previous tick).
        if (string.IsNullOrWhiteSpace(containerId))
        {
            if (request.PublicVideoUrl is null)
            {
                return new(
                    PublishOutcome.PermanentFailure,
                    ErrorCode: "missing_public_url",
                    ErrorMessage: "Instagram Reels requires a publicly accessible HTTPS video URL. Configure Cloudflare R2 (Storage:R2:*) in User Secrets.");
            }

            var caption = BuildCaption(request.Title, request.Description, request.Hashtags);
            var form = new Dictionary<string, string>
            {
                ["media_type"] = "REELS",
                ["video_url"] = request.PublicVideoUrl.ToString(),
                ["caption"] = caption,
                ["share_to_feed"] = "true",
                ["is_ai_generated"] = request.IsAiGenerated ? "true" : "false",
                ["access_token"] = token
            };

            using var resp = await httpClient.PostAsync(
                $"https://graph.facebook.com/{GraphVersion}/{igUserId}/media",
                new FormUrlEncodedContent(form),
                cancellationToken);

            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return MapMetaError((int)resp.StatusCode, body, null);

            using var doc = JsonDocument.Parse(body);
            containerId = doc.RootElement.GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(containerId))
                return new(PublishOutcome.PermanentFailure, ErrorCode: "missing_container_id", ErrorMessage: body);
        }

        // Step 2: Check container processing status.
        using (var statusResp = await httpClient.GetAsync(
            $"https://graph.facebook.com/{GraphVersion}/{containerId}?fields=status_code,status&access_token={Uri.EscapeDataString(token)}",
            cancellationToken))
        {
            var statusBody = await statusResp.Content.ReadAsStringAsync(cancellationToken);
            if (!statusResp.IsSuccessStatusCode)
                return MapMetaError((int)statusResp.StatusCode, statusBody, containerId);

            using var statusDoc = JsonDocument.Parse(statusBody);
            var code = statusDoc.RootElement.TryGetProperty("status_code", out var sc) ? sc.GetString() : "IN_PROGRESS";

            if (string.Equals(code, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase))
            {
                return new(
                    PublishOutcome.Processing,
                    ExternalContainerId: containerId,
                    AiLabelApplied: request.IsAiGenerated,
                    HttpStatusCode: (int)statusResp.StatusCode,
                    RawSummary: "Instagram container still processing.");
            }

            if (string.Equals(code, "EXPIRED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(code, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                return new(
                    PublishOutcome.PermanentFailure,
                    ExternalContainerId: containerId,
                    HttpStatusCode: (int)statusResp.StatusCode,
                    ErrorCode: $"container_{(code ?? "error").ToLowerInvariant()}",
                    ErrorMessage: statusBody);
            }

            if (string.Equals(code, "PUBLISHED", StringComparison.OrdinalIgnoreCase))
            {
                return new(
                    PublishOutcome.Published,
                    ExternalContainerId: containerId,
                    ExternalPostId: containerId,
                    AiLabelApplied: request.IsAiGenerated,
                    HttpStatusCode: (int)statusResp.StatusCode,
                    RawSummary: "Container already published.");
            }
        }

        // Step 3: Publish the finished container.
        var pubForm = new Dictionary<string, string>
        {
            ["creation_id"] = containerId,
            ["access_token"] = token
        };

        using var pubResp = await httpClient.PostAsync(
            $"https://graph.facebook.com/{GraphVersion}/{igUserId}/media_publish",
            new FormUrlEncodedContent(pubForm),
            cancellationToken);

        var pubBody = await pubResp.Content.ReadAsStringAsync(cancellationToken);
        if (!pubResp.IsSuccessStatusCode)
            return MapMetaError((int)pubResp.StatusCode, pubBody, containerId);

        using var pubDoc = JsonDocument.Parse(pubBody);
        var mediaId = pubDoc.RootElement.GetProperty("id").GetString();

        return new(
            PublishOutcome.Published,
            ExternalContainerId: containerId,
            ExternalPostId: mediaId,
            ExternalPostUrl: null, // Permalink lookup optional via GET /{mediaId}?fields=permalink
            AiLabelApplied: request.IsAiGenerated,
            HttpStatusCode: (int)pubResp.StatusCode,
            RawSummary: $"Published Instagram Reel mediaId={mediaId}");
    }

    public async Task<AccountHealthResult> CheckHealthAsync(
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"https://graph.facebook.com/{GraphVersion}/{credentials.ExternalAccountId}/content_publishing_limit" +
            $"?fields=quota_usage,config&access_token={Uri.EscapeDataString(credentials.AccessToken)}";

        try
        {
            using var resp = await httpClient.GetAsync(url, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new(false, ErrorMessage: $"HTTP {(int)resp.StatusCode}: {body}");

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0)
            {
                var row = data[0];
                var used = row.TryGetProperty("quota_usage", out var qu) ? qu.GetInt32() : 0;
                var total = row.TryGetProperty("config", out var cfg) && cfg.TryGetProperty("quota_total", out var qt)
                    ? qt.GetInt32()
                    : Capabilities.DailyPublishLimit;
                return new(true, Math.Max(0, total - used));
            }

            return new(true, Capabilities.DailyPublishLimit);
        }
        catch (Exception ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }
    }

    private static PublishResult MapMetaError(int statusCode, string body, string? containerId)
    {
        var retryable = statusCode == 429 || statusCode >= 500
                        || body.Contains("2207003", StringComparison.Ordinal) // media download timeout
                        || body.Contains("2207042", StringComparison.Ordinal); // 24h cap reached

        return new(
            retryable ? PublishOutcome.RetryableFailure : PublishOutcome.PermanentFailure,
            ExternalContainerId: containerId,
            HttpStatusCode: statusCode,
            ErrorCode: retryable ? "meta_retryable" : "meta_error",
            ErrorMessage: body);
    }

    private static string BuildCaption(string title, string description, IReadOnlyList<string> hashtags)
    {
        var tags = string.Join(" ", hashtags.Select(h => h.StartsWith('#') ? h : $"#{h}"));
        var full = $"{title.Trim()}\n\n{description.Trim()}\n\n{tags}".Trim();
        return full.Length > 2200 ? full[..2200] : full;
    }
}
