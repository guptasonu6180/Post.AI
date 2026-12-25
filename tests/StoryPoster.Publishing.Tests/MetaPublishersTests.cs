using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using StoryPoster.Publishing.Abstractions;
using StoryPoster.Publishing.Meta;

namespace StoryPoster.Publishing.Tests;

public class MetaPublishersTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content is FormUrlEncodedContent or StringContent)
                body = await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add((request.Method, request.RequestUri?.ToString() ?? "", body));
            return await handler(request, cancellationToken);
        }
    }

    private static IConfiguration MetaConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OAuth:Meta:AppId"] = "meta-app-1",
                ["OAuth:Meta:AppSecret"] = "meta-secret-2",
                ["OAuth:Meta:GraphVersion"] = "v27.0"
            }).Build();

    [Fact]
    public async Task Instagram_WithoutPublicUrl_FailsClearly()
    {
        var pub = new InstagramReelsPublisher(new HttpClient(), MetaConfig());
        var res = await pub.PublishAsync(new PublishRequest(
            Guid.NewGuid(), "idem-ig-1", "Title", "Desc", ["#Shorts"],
            LocalVideoPath: "local.mp4", PublicVideoUrl: null, IsAiGenerated: true,
            ScheduledUtc: null, ExistingExternalContainerId: null,
            new SocialAccountCredentials("ig123", "tok", null, null)));

        Assert.Equal(PublishOutcome.PermanentFailure, res.Outcome);
        Assert.Equal("missing_public_url", res.ErrorCode);
    }

    [Fact]
    public async Task Instagram_CreateContainer_ReturnsProcessingThenPublishesOnFinish()
    {
        var call = 0;
        var handler = new StubHandler((req, _) =>
        {
            call++;
            var uri = req.RequestUri!.ToString();
            if (uri.EndsWith("/media"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"container_99"}""", Encoding.UTF8, "application/json")
                });
            if (uri.Contains("fields=status_code"))
            {
                var status = call == 2 ? "IN_PROGRESS" : "FINISHED";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"status_code":"{{status}}"}""", Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"ig_media_777"}""", Encoding.UTF8, "application/json")
            });
        });

        var pub = new InstagramReelsPublisher(new HttpClient(handler), MetaConfig());
        var creds = new SocialAccountCredentials("ig123", "tok", null, null);
        var url = new Uri("https://example.r2.cloudflarestorage.com/reel.mp4");

        // Tick 1: creates container with is_ai_generated=true, returns Processing
        var first = await pub.PublishAsync(new PublishRequest(
            Guid.NewGuid(), "idem-ig-2", "Title", "Desc", ["#Mahabharata"],
            null, url, IsAiGenerated: true, null, null, creds));

        Assert.Equal(PublishOutcome.Processing, first.Outcome);
        Assert.Equal("container_99", first.ExternalContainerId);
        Assert.Contains("is_ai_generated=true", handler.Requests[0].Body);

        // Tick 2: resumes with container ID, sees FINISHED, publishes!
        var second = await pub.PublishAsync(new PublishRequest(
            Guid.NewGuid(), "idem-ig-2", "Title", "Desc", ["#Mahabharata"],
            null, url, IsAiGenerated: true, null, first.ExternalContainerId, creds));

        Assert.Equal(PublishOutcome.Published, second.Outcome);
        Assert.Equal("ig_media_777", second.ExternalPostId);
        Assert.True(second.AiLabelApplied);
    }

    [Fact]
    public async Task Instagram_CheckHealth_ComputesRemainingQuota()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"quota_usage":12,"config":{"quota_total":100,"quota_duration":86400}}]}""", Encoding.UTF8, "application/json")
        }));

        var pub = new InstagramReelsPublisher(new HttpClient(handler), MetaConfig());
        var health = await pub.CheckHealthAsync(new SocialAccountCredentials("ig123", "tok", null, null));

        Assert.True(health.IsHealthy);
        Assert.Equal(88, health.RemainingDailyQuota);
    }

    [Fact]
    public async Task Facebook_ThreePhaseUpload_SetsAiGeneratedFlagOnFinish()
    {
        var mp4 = Path.Combine(Path.GetTempPath(), $"sp_fb_{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(mp4, [1, 2, 3, 4]);
        try
        {
            var handler = new StubHandler(async (req, ct) =>
            {
                var uri = req.RequestUri!.ToString();
                if (uri.Contains("rupload.facebook.com"))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"success":true}""", Encoding.UTF8, "application/json")
                    };

                var body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : "";
                if (body.Contains("upload_phase=start"))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"video_id":"fb_reel_55","upload_url":"https://rupload.facebook.com/video-upload/v27.0/fb_reel_55"}""", Encoding.UTF8, "application/json")
                    };

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"success":true}""", Encoding.UTF8, "application/json")
                };
            });

            var pub = new FacebookReelsPublisher(new HttpClient(handler), MetaConfig());
            var res = await pub.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-fb-1", "Vidura Niti", "Lesson", ["#Reels"],
                mp4, null, IsAiGenerated: true, null, null,
                new SocialAccountCredentials("page99", "ptok", null, null)));

            Assert.Equal(PublishOutcome.Published, res.Outcome);
            Assert.Equal("fb_reel_55", res.ExternalPostId);
            Assert.Equal("https://www.facebook.com/reel/fb_reel_55", res.ExternalPostUrl);
            Assert.True(res.AiLabelApplied);
            Assert.Equal(3, handler.Requests.Count);
            Assert.Contains("is_ai_generated=true", handler.Requests[2].Body);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public async Task Facebook_OnUploadTimeout_ReturnsNeedsManualCheck()
    {
        var mp4 = Path.Combine(Path.GetTempPath(), $"sp_fb_to_{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(mp4, [1, 2, 3, 4]);
        try
        {
            var handler = new StubHandler((req, _) =>
            {
                if (req.RequestUri!.ToString().Contains("rupload.facebook.com"))
                    throw new TaskCanceledException("timeout");

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"video_id":"fb_to_1","upload_url":"https://rupload.facebook.com/video-upload/v27.0/fb_to_1"}""", Encoding.UTF8, "application/json")
                });
            });

            var pub = new FacebookReelsPublisher(new HttpClient(handler), MetaConfig());
            var res = await pub.PublishAsync(new PublishRequest(
                Guid.NewGuid(), "idem-fb-2", "Title", "Desc", [],
                mp4, null, true, null, null,
                new SocialAccountCredentials("page99", "ptok", null, null)));

            Assert.Equal(PublishOutcome.NeedsManualCheck, res.Outcome);
            Assert.Equal("fb_to_1", res.ExternalContainerId);
        }
        finally { File.Delete(mp4); }
    }

    [Fact]
    public void MetaOAuthService_BuildAuthorizationUrl_ContainsAllScopes()
    {
        var oauth = new MetaOAuthService(new HttpClient(), MetaConfig());
        var url = oauth.BuildAuthorizationUrl("https://localhost:7106/oauth/meta/callback", "csrf-m").ToString();

        Assert.Contains("pages_show_list", url);
        Assert.Contains("pages_read_engagement", url);
        Assert.Contains("pages_manage_posts", url);
        Assert.Contains("instagram_basic", url);
        Assert.Contains("instagram_content_publish", url);
        Assert.Contains("state=csrf-m", url);
    }
}
