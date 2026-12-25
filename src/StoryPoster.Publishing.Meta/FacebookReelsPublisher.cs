using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.Meta;

/// <summary>
/// Facebook Page Reels publisher via Meta Graph API (3-phase video_reels flow).
/// Supports direct local binary upload OR public file_url, and sets is_ai_generated=true at finish phase.
/// Daily limit: 30 Reels per rolling 24-hour window.
/// </summary>
public sealed class FacebookReelsPublisher(HttpClient httpClient, IConfiguration configuration) : ISocialPublisher
{
    public string PlatformKey => PlatformKeys.Facebook;
    private string GraphVersion => configuration["OAuth:Meta:GraphVersion"] ?? "v27.0";

    public PlatformCapabilities Capabilities { get; } = new(
        SupportsDirectUpload: true,
        RequiresPublicVideoUrl: false,
        SupportsAiDisclosureFlag: true,
        SupportsScheduledPublish: false,
        MaxTitleLength: 0,
        MaxCaptionLength: 2200,
        DailyPublishLimit: 30);

    public async Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken cancellationToken = default)
    {
        var pageId = request.Credentials.ExternalAccountId;
        var token = request.Credentials.AccessToken;
        var hasLocal = !string.IsNullOrWhiteSpace(request.LocalVideoPath) && File.Exists(request.LocalVideoPath);

        if (!hasLocal && request.PublicVideoUrl is null)
            return new(PublishOutcome.PermanentFailure, ErrorCode: "missing_video", ErrorMessage: "Neither local video file nor public video URL was provided.");

        var videoId = request.ExistingExternalContainerId;
        string? uploadUrl = null;

        // Step 1: Initialize upload session
        if (string.IsNullOrWhiteSpace(videoId))
        {
            var startForm = new Dictionary<string, string>
            {
                ["upload_phase"] = "start",
                ["access_token"] = token
            };

            using var startResp = await httpClient.PostAsync(
                $"https://graph.facebook.com/{GraphVersion}/{pageId}/video_reels",
                new FormUrlEncodedContent(startForm),
                cancellationToken);

            var startBody = await startResp.Content.ReadAsStringAsync(cancellationToken);
            if (!startResp.IsSuccessStatusCode)
                return new(startResp.StatusCode == System.Net.HttpStatusCode.TooManyRequests || (int)startResp.StatusCode >= 500
                    ? PublishOutcome.RetryableFailure : PublishOutcome.PermanentFailure,
                    HttpStatusCode: (int)startResp.StatusCode, ErrorCode: "fb_start_failed", ErrorMessage: startBody);

            using var startDoc = JsonDocument.Parse(startBody);
            videoId = startDoc.RootElement.GetProperty("video_id").GetString();
            uploadUrl = startDoc.RootElement.TryGetProperty("upload_url", out var uu)
                ? uu.GetString()
                : $"https://rupload.facebook.com/video-upload/{GraphVersion}/{videoId}";

            // Step 2: Upload video (binary stream preferred when local file exists; otherwise file_url).
            using var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
            uploadReq.Headers.TryAddWithoutValidation("Authorization", $"OAuth {token}");

            FileStream? fs = null;
            try
            {
                if (hasLocal)
                {
                    var fi = new FileInfo(request.LocalVideoPath!);
                    fs = File.OpenRead(request.LocalVideoPath!);
                    uploadReq.Headers.TryAddWithoutValidation("offset", "0");
                    uploadReq.Headers.TryAddWithoutValidation("file_size", fi.Length.ToString());
                    uploadReq.Content = new StreamContent(fs);
                    uploadReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                }
                else
                {
                    uploadReq.Headers.TryAddWithoutValidation("file_url", request.PublicVideoUrl!.ToString());
                }

                using var uploadResp = await httpClient.SendAsync(uploadReq, cancellationToken);
                var uploadBody = await uploadResp.Content.ReadAsStringAsync(cancellationToken);
                if (!uploadResp.IsSuccessStatusCode)
                {
                    return new(
                        (int)uploadResp.StatusCode >= 500 ? PublishOutcome.RetryableFailure : PublishOutcome.PermanentFailure,
                        ExternalContainerId: videoId,
                        HttpStatusCode: (int)uploadResp.StatusCode,
                        ErrorCode: "fb_upload_failed",
                        ErrorMessage: uploadBody);
                }
            }
            catch (TaskCanceledException)
            {
                return new(
                    PublishOutcome.NeedsManualCheck,
                    ExternalContainerId: videoId,
                    ErrorCode: "fb_upload_timeout",
                    ErrorMessage: "Upload timed out while sending Reel to Facebook. Verify in Meta Business Suite before retrying.");
            }
            finally
            {
                if (fs is not null) await fs.DisposeAsync();
            }
        }

        // Step 3: Finish & publish with is_ai_generated flag (cannot be added retroactively!).
        var caption = BuildCaption(request.Title, request.Description, request.Hashtags);
        var finishForm = new Dictionary<string, string>
        {
            ["access_token"] = token,
            ["video_id"] = videoId!,
            ["upload_phase"] = "finish",
            ["video_state"] = "PUBLISHED",
            ["description"] = caption,
            ["is_ai_generated"] = request.IsAiGenerated ? "true" : "false"
        };

        using var finishResp = await httpClient.PostAsync(
            $"https://graph.facebook.com/{GraphVersion}/{pageId}/video_reels",
            new FormUrlEncodedContent(finishForm),
            cancellationToken);

        var finishBody = await finishResp.Content.ReadAsStringAsync(cancellationToken);
        if (!finishResp.IsSuccessStatusCode)
        {
            return new(
                finishResp.StatusCode == System.Net.HttpStatusCode.TooManyRequests || (int)finishResp.StatusCode >= 500
                    ? PublishOutcome.RetryableFailure : PublishOutcome.PermanentFailure,
                ExternalContainerId: videoId,
                HttpStatusCode: (int)finishResp.StatusCode,
                ErrorCode: "fb_finish_failed",
                ErrorMessage: finishBody);
        }

        return new(
            PublishOutcome.Published,
            ExternalContainerId: videoId,
            ExternalPostId: videoId,
            ExternalPostUrl: $"https://www.facebook.com/reel/{videoId}",
            AiLabelApplied: request.IsAiGenerated,
            HttpStatusCode: (int)finishResp.StatusCode,
            RawSummary: $"Published Facebook Reel videoId={videoId}");
    }

    public async Task<AccountHealthResult> CheckHealthAsync(
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"https://graph.facebook.com/{GraphVersion}/{credentials.ExternalAccountId}" +
            $"?fields=id,name&access_token={Uri.EscapeDataString(credentials.AccessToken)}";

        try
        {
            using var resp = await httpClient.GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                return new(false, ErrorMessage: $"HTTP {(int)resp.StatusCode}: {body}");
            }

            return new(true, Capabilities.DailyPublishLimit);
        }
        catch (Exception ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }
    }

    private static string BuildCaption(string title, string description, IReadOnlyList<string> hashtags)
    {
        var tags = string.Join(" ", hashtags.Select(h => h.StartsWith('#') ? h : $"#{h}"));
        var full = $"{title.Trim()}\n\n{description.Trim()}\n\n{tags}".Trim();
        return full.Length > 2200 ? full[..2200] : full;
    }
}
