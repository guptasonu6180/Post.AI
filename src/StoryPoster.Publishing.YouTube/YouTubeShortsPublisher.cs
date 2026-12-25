using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.YouTube;

/// <summary>
/// YouTube Data API v3 Shorts publisher using resumable upload (videos.insert).
/// Sets status.containsSyntheticMedia automatically for AI-generated content compliance.
/// Never retries blindly on ambiguous timeouts after streaming video bytes.
/// </summary>
public sealed class YouTubeShortsPublisher(HttpClient httpClient) : ISocialPublisher
{
    public string PlatformKey => PlatformKeys.YouTube;

    public PlatformCapabilities Capabilities { get; } = new(
        SupportsDirectUpload: true,
        RequiresPublicVideoUrl: false,
        SupportsAiDisclosureFlag: true,
        SupportsScheduledPublish: true,
        MaxTitleLength: 100,
        MaxCaptionLength: 5000,
        DailyPublishLimit: 100);

    public async Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.LocalVideoPath) || !File.Exists(request.LocalVideoPath))
            return new(PublishOutcome.PermanentFailure, ErrorCode: "missing_video", ErrorMessage: "Local video file does not exist.");

        var fileInfo = new FileInfo(request.LocalVideoPath);
        var uploadSessionUri = request.ExistingExternalContainerId;

        // Step 1: Initialize resumable upload session (unless resuming an existing session URI).
        if (string.IsNullOrWhiteSpace(uploadSessionUri))
        {
            var title = BuildTitle(request.Title);
            var description = BuildDescription(request.Description, request.Hashtags);
            var tags = request.Hashtags.Select(h => h.TrimStart('#')).Where(h => !string.IsNullOrWhiteSpace(h)).Take(15).ToArray();

            var privacy = request.ScheduledUtc.HasValue && request.ScheduledUtc.Value > DateTimeOffset.UtcNow.AddMinutes(2)
                ? "private"
                : "public";

            var statusPayload = new Dictionary<string, object?>
            {
                ["privacyStatus"] = privacy,
                ["selfDeclaredMadeForKids"] = false,
                ["containsSyntheticMedia"] = request.IsAiGenerated
            };
            if (privacy == "private" && request.ScheduledUtc.HasValue)
            {
                statusPayload["publishAt"] = request.ScheduledUtc.Value.ToUniversalTime().ToString("O");
            }

            var metadata = new
            {
                snippet = new
                {
                    title,
                    description,
                    tags,
                    categoryId = "22" // People & Blogs (general storytelling)
                },
                status = statusPayload
            };

            using var initReq = new HttpRequestMessage(
                HttpMethod.Post,
                "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status")
            {
                Content = JsonContent.Create(metadata)
            };
            initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Credentials.AccessToken);
            initReq.Headers.Add("X-Upload-Content-Length", fileInfo.Length.ToString());
            initReq.Headers.Add("X-Upload-Content-Type", "video/mp4");

            HttpResponseMessage initResp;
            try
            {
                initResp = await httpClient.SendAsync(initReq, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                return new(PublishOutcome.RetryableFailure, ErrorCode: "network_init", ErrorMessage: ex.Message);
            }

            using (initResp)
            {
                if (initResp.StatusCode is HttpStatusCode.TooManyRequests || (int)initResp.StatusCode >= 500)
                {
                    var err = await initResp.Content.ReadAsStringAsync(cancellationToken);
                    return new(PublishOutcome.RetryableFailure, HttpStatusCode: (int)initResp.StatusCode, ErrorCode: "init_retryable", ErrorMessage: err);
                }

                if (!initResp.IsSuccessStatusCode)
                {
                    var err = await initResp.Content.ReadAsStringAsync(cancellationToken);
                    return new(PublishOutcome.PermanentFailure, HttpStatusCode: (int)initResp.StatusCode, ErrorCode: "init_failed", ErrorMessage: err);
                }

                uploadSessionUri = initResp.Headers.Location?.ToString();
                if (string.IsNullOrWhiteSpace(uploadSessionUri))
                    return new(PublishOutcome.PermanentFailure, HttpStatusCode: (int)initResp.StatusCode, ErrorCode: "missing_location", ErrorMessage: "YouTube did not return a resumable upload Location header.");
            }
        }

        // Step 2: Stream MP4 binary to the resumable session URI.
        try
        {
            await using var fileStream = File.OpenRead(request.LocalVideoPath);
            using var putReq = new HttpRequestMessage(HttpMethod.Put, uploadSessionUri)
            {
                Content = new StreamContent(fileStream)
            };
            putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            putReq.Content.Headers.ContentLength = fileInfo.Length;
            putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Credentials.AccessToken);

            using var putResp = await httpClient.SendAsync(putReq, cancellationToken);
            var body = await putResp.Content.ReadAsStringAsync(cancellationToken);

            if (putResp.StatusCode is HttpStatusCode.TooManyRequests || (int)putResp.StatusCode >= 500)
            {
                // Preserve session URI so retries resume instead of creating a duplicate video!
                return new(
                    PublishOutcome.RetryableFailure,
                    ExternalContainerId: uploadSessionUri,
                    HttpStatusCode: (int)putResp.StatusCode,
                    ErrorCode: "upload_retryable",
                    ErrorMessage: body);
            }

            if (!putResp.IsSuccessStatusCode)
            {
                return new(
                    PublishOutcome.PermanentFailure,
                    ExternalContainerId: uploadSessionUri,
                    HttpStatusCode: (int)putResp.StatusCode,
                    ErrorCode: "upload_failed",
                    ErrorMessage: body);
            }

            using var doc = JsonDocument.Parse(body);
            var videoId = doc.RootElement.GetProperty("id").GetString();
            var postUrl = string.IsNullOrWhiteSpace(videoId) ? null : $"https://youtube.com/shorts/{videoId}";

            return new(
                PublishOutcome.Published,
                ExternalContainerId: uploadSessionUri,
                ExternalPostId: videoId,
                ExternalPostUrl: postUrl,
                AiLabelApplied: request.IsAiGenerated,
                HttpStatusCode: (int)putResp.StatusCode,
                RawSummary: $"Uploaded videoId={videoId}");
        }
        catch (TaskCanceledException)
        {
            // Ambiguous outcome after PUT started: require manual check instead of blind duplicate upload!
            return new(
                PublishOutcome.NeedsManualCheck,
                ExternalContainerId: uploadSessionUri,
                ErrorCode: "upload_timeout",
                ErrorMessage: "Upload timed out while streaming MP4 bytes. Check YouTube Studio before retrying to prevent duplicates.");
        }
        catch (HttpRequestException ex)
        {
            return new(
                PublishOutcome.NeedsManualCheck,
                ExternalContainerId: uploadSessionUri,
                ErrorCode: "upload_network_ambiguous",
                ErrorMessage: $"Connection dropped during upload: {ex.Message}. Check YouTube Studio before retrying.");
        }
    }

    public async Task<AccountHealthResult> CheckHealthAsync(
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        using var req = new HttpRequestMessage(
            HttpMethod.Get,
            "https://www.googleapis.com/youtube/v3/channels?part=id&mine=true");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);

        try
        {
            using var resp = await httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                return new(false, ErrorMessage: $"HTTP {(int)resp.StatusCode}: {body}");
            }

            return new(true, RemainingDailyQuota: Capabilities.DailyPublishLimit);
        }
        catch (Exception ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }
    }

    private static string BuildTitle(string raw)
    {
        var t = raw.Trim();
        if (!t.Contains("#Shorts", StringComparison.OrdinalIgnoreCase) && t.Length <= 92)
            t = $"{t} #Shorts";
        return t.Length > 100 ? t[..100] : t;
    }

    private static string BuildDescription(string desc, IReadOnlyList<string> hashtags)
    {
        var tagsLine = hashtags.Count > 0
            ? string.Join(" ", hashtags.Select(h => h.StartsWith('#') ? h : $"#{h}"))
            : "#Shorts";
        var combined = $"{desc.Trim()}\n\n{tagsLine}".Trim();
        return combined.Length > 5000 ? combined[..5000] : combined;
    }
}
