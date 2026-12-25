using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using StoryPoster.Publishing.Abstractions;
using StoryPoster.Publishing.YouTube;

namespace StoryPoster.Publishing.Tests;

public class YouTubePublisherTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content is not null && request.Content.Headers.ContentType?.MediaType == "application/json")
                body = await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add((request.Method, request.RequestUri?.ToString() ?? "", body));
            return await handler(request, cancellationToken);
        }
    }

    private static string CreateTempMp4()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sp_yt_test_{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, [0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70]);
        return path;
    }

    [Fact]
    public async Task PublishAsync_InitializesResumableUploadWithSyntheticFlag_AndReturnsShortsUrl()
    {
        var mp4 = CreateTempMp4();
        try
        {
            const string sessionUri = "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&upload_id=abc123";
            var handler = new StubHandler((req, _) =>
            {
                if (req.Method == HttpMethod.Post)
                {
                    var resp = new HttpResponseMessage(HttpStatusCode.OK);
                    resp.Headers.Location = new Uri(sessionUri);
                    return Task.FromResult(resp);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("""{"id":"ytShort99"}""", Encoding.UTF8, "application/json")
                });
            });

            var publisher = new YouTubeShortsPublisher(new HttpClient(handler));
            var result = await publisher.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-1", "Vidura's Counsel", "Mahabharata lesson.",
                ["#Mahabharata"], mp4, null, IsAiGenerated: true,
                ScheduledUtc: null, ExistingExternalContainerId: null,
                new SocialAccountCredentials("UC123", "token", null, null)));

            Assert.Equal(PublishOutcome.Published, result.Outcome);
            Assert.Equal("ytShort99", result.ExternalPostId);
            Assert.Equal("https://youtube.com/shorts/ytShort99", result.ExternalPostUrl);
            Assert.True(result.AiLabelApplied);
            Assert.Equal(sessionUri, result.ExternalContainerId);
            Assert.Equal(2, handler.Requests.Count);
            Assert.Contains("\"containsSyntheticMedia\":true", handler.Requests[0].Body);
            Assert.Contains("#Shorts", handler.Requests[0].Body);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public async Task PublishAsync_WithExistingSessionUri_SkipsInitAndResumesPut()
    {
        var mp4 = CreateTempMp4();
        try
        {
            const string existingSession = "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&upload_id=existing";
            var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"resumed1"}""", Encoding.UTF8, "application/json")
            }));

            var publisher = new YouTubeShortsPublisher(new HttpClient(handler));
            var result = await publisher.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-2", "Title", "Desc", [], mp4, null, true, null,
                ExistingExternalContainerId: existingSession,
                new SocialAccountCredentials("UC123", "token", null, null)));

            Assert.Equal(PublishOutcome.Published, result.Outcome);
            Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Put, handler.Requests[0].Method);
            Assert.Equal(existingSession, handler.Requests[0].Uri);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public async Task PublishAsync_On429DuringPut_ReturnsRetryableAndPreservesSessionUri()
    {
        var mp4 = CreateTempMp4();
        try
        {
            const string sessionUri = "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&upload_id=retry429";
            var handler = new StubHandler((req, _) =>
            {
                if (req.Method == HttpMethod.Post)
                {
                    var r = new HttpResponseMessage(HttpStatusCode.OK);
                    r.Headers.Location = new Uri(sessionUri);
                    return Task.FromResult(r);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("rateLimitExceeded")
                });
            });

            var publisher = new YouTubeShortsPublisher(new HttpClient(handler));
            var result = await publisher.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-3", "Title", "Desc", [], mp4, null, true, null, null,
                new SocialAccountCredentials("UC123", "token", null, null)));

            Assert.Equal(PublishOutcome.RetryableFailure, result.Outcome);
            Assert.Equal(429, result.HttpStatusCode);
            Assert.Equal(sessionUri, result.ExternalContainerId);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public async Task PublishAsync_OnTimeoutDuringPut_ReturnsNeedsManualCheck()
    {
        var mp4 = CreateTempMp4();
        try
        {
            const string sessionUri = "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&upload_id=timeout";
            var handler = new StubHandler((req, _) =>
            {
                if (req.Method == HttpMethod.Post)
                {
                    var r = new HttpResponseMessage(HttpStatusCode.OK);
                    r.Headers.Location = new Uri(sessionUri);
                    return Task.FromResult(r);
                }
                throw new TaskCanceledException("simulated timeout");
            });

            var publisher = new YouTubeShortsPublisher(new HttpClient(handler));
            var result = await publisher.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-4", "Title", "Desc", [], mp4, null, true, null, null,
                new SocialAccountCredentials("UC123", "token", null, null)));

            Assert.Equal(PublishOutcome.NeedsManualCheck, result.Outcome);
            Assert.Equal(sessionUri, result.ExternalContainerId);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public void BuildAuthorizationUrl_IncludesOfflineConsentAndRequiredScopes()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OAuth:YouTube:ClientId"] = "client-id-123",
                ["OAuth:YouTube:ClientSecret"] = "secret-456"
            }).Build();

        var oauth = new YouTubeOAuthService(new HttpClient(), config);
        var uri = oauth.BuildAuthorizationUrl("https://localhost:7106/oauth/youtube/callback", "csrf-xyz").ToString();

        Assert.Contains("access_type=offline", uri);
        Assert.Contains("prompt=consent", uri);
        Assert.Contains("youtube.upload", uri);
        Assert.Contains("youtube.readonly", uri);
        Assert.Contains("yt-analytics.readonly", uri);
        Assert.Contains("state=csrf-xyz", uri);
    }

    [Fact]
    public async Task AnalyticsProvider_ParsesMetricsRow()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"rows":[[1250,95,12,7,18.5,82.4]]}""", Encoding.UTF8, "application/json")
        }));

        var analytics = new YouTubeAnalyticsProvider(new HttpClient(handler));
        var res = await analytics.GetVideoMetricsAsync("ytShort99", new SocialAccountCredentials("UC123", "tok", null, null));

        Assert.True(res.Succeeded);
        Assert.Equal(1250, res.Views);
        Assert.Equal(95, res.Likes);
        Assert.Equal(12, res.Comments);
        Assert.Equal(7, res.Shares);
        Assert.Equal(1110.0, res.WatchTimeSeconds, 1);
        Assert.Equal(82.4, res.AverageViewPercentage, 1);
    }
}
