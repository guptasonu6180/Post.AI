using Microsoft.Extensions.Configuration;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Providers.AI;

namespace StoryPoster.Agent.Tests;

public class ScriptGeneratorAndRecoveryTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }

    private sealed class FakeAgentRepo : IAgentRepository
    {
        public AutomationSettings Settings { get; set; } = new()
        {
            Id = 1,
            ActiveScriptProvider = "Claude",
            ActiveScriptModel = "claude-haiku-4-5",
            DailyAiBudgetUsd = 0.50m,
            MonthlyAiBudgetUsd = 5.00m
        };
        public List<AiSpendLedger> Ledger { get; } = [];
        public List<Series> Series { get; } = [];
        public Task<AutomationSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
        public Task SaveSettingsAsync(AutomationSettings s, CancellationToken ct = default) { Settings = s; return Task.CompletedTask; }
        public Task<decimal> GetSpendSumAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken ct = default) =>
            Task.FromResult(Ledger.Where(x => x.OccurredAtUtc >= f && x.OccurredAtUtc < t).Sum(x => x.EstimatedCostUsd));
        public Task AddSpendEntryAsync(AiSpendLedger e, CancellationToken ct = default) { Ledger.Add(e); return Task.CompletedTask; }
        public Task AddAgentRunAsync(AgentRun r, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentActionLogAsync(AgentActionLog l, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentRun>>([]);
        public Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentActionLog>>([]);
        public Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Series>>(Series);
        public Task<Series?> GetSeriesWithDetailsAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Series.FirstOrDefault(s => s.Id == id));
        public Task AddSeriesAsync(Series s, CancellationToken ct = default) { Series.Add(s); return Task.CompletedTask; }
        public Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(EpisodeApprovalStatus st, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Episode>>([]);
        public Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(PublishStatus? st = null, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishTarget>>([]);
        public Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<VideoAnalyticsSnapshot>>([]);
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ScriptedChatClient(string provider, Func<AgentChatRequest, AgentChatResponse> onCall) : IAgentChatClient
    {
        public int Calls { get; private set; }
        public AgentChatRequest? LastRequest { get; private set; }
        public string ProviderName => provider;
        public bool IsConfigured => true;
        public string DefaultModel => "test-model";
        public Task<AgentChatResponse> CompleteAsync(AgentChatRequest request, CancellationToken ct = default)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(onCall(request));
        }
    }

    private sealed class FixedScriptResolver(IScriptGenerator generator) : IScriptGeneratorResolver
    {
        public IScriptGenerator Resolve(string providerName) => generator;
        public IReadOnlyList<(string, bool, string, string)> ListProviders() => [(generator.ProviderName, true, "m", "")];
    }

    [Fact]
    public void ScriptGeneratorResolver_NeverFallsBackToMockWhenLiveKeysMissing()
    {
        var emptyCfg = new ConfigurationBuilder().Build();
        var resolver = new ScriptGeneratorResolver(
            new MockScriptGenerator(),
            new AnthropicClaudeChatClient(new HttpClient(), emptyCfg),
            new GoogleGeminiChatClient(new HttpClient(), emptyCfg));

        Assert.Throws<InvalidOperationException>(() => resolver.Resolve("Claude"));
        Assert.Throws<InvalidOperationException>(() => resolver.Resolve("Gemini"));
        Assert.Throws<InvalidOperationException>(() => resolver.Resolve("UnknownProvider"));
        Assert.Equal("Mock", resolver.Resolve("Mock").ProviderName);
    }

    [Fact]
    public async Task ChatClientScriptGenerator_CricketRequiresVerifiedSources_AndPassesThemInPrompt()
    {
        var chat = new ScriptedChatClient("Claude", _ => new AgentChatResponse(
            "Claude", "claude-haiku-4-5",
            """
            {
              "hookText": "Big moment in Melbourne.",
              "storyText": "Based solely on the linked scorecard report.",
              "teaserOrLessonText": "Check the source link below.",
              "captionTitle": "Boxing Day Test Recap",
              "captionDescription": "Verified summary only.",
              "hashtags": ["#BoxingDay", "#Cricket", "#Shorts"],
              "sourceNote": "Verified ESPNcricinfo link",
              "traditionType": "NotApplicable",
              "scenes": [{"sceneIndex": 1, "narrationSegment": "Intro", "imagePrompt": "Stylized cricket stadium lights", "motionPreset": "ZoomIn"}]
            }
            """,
            [], 300, 200, 0.002m));

        var gen = new ChatClientScriptGenerator(chat);

        // No verified sources -> blocked!
        await Assert.ThrowsAsync<InvalidOperationException>(() => gen.GenerateScriptAsync(
            new ScriptDraftRequest("Boxing Day Test", ContentType.Cricket, ContentLanguage.English, 1, 1, "Title", "Sum", 55, [])));
        Assert.Equal(0, chat.Calls);

        // With verified sources -> allowed and strictly grounded!
        var res = await gen.GenerateScriptAsync(
            new ScriptDraftRequest("Boxing Day Test", ContentType.Cricket, ContentLanguage.English, 1, 1, "Title", "Sum", 55,
                ["Official Scorecard: https://example.com/scorecard"]));

        Assert.Equal(1, chat.Calls);
        Assert.Contains("NEVER invent scores", chat.LastRequest!.SystemPrompt);
        Assert.Contains("https://example.com/scorecard", chat.LastRequest.Messages[0].Content);
        Assert.Equal("Claude", res.ProviderName);
        Assert.Equal(TraditionType.NotApplicable, res.TraditionType);
    }

    [Fact]
    public async Task SeriesPlanningService_BlocksLiveScriptProviderWhenBudgetExceeded_AndLogsSpendWhenAllowed()
    {
        var repo = new FakeAgentRepo();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        repo.Ledger.Add(new AiSpendLedger { Category = AiSpendCategory.Image, ProviderName = "Test", ModelName = "m", EstimatedCostUsd = 0.50m, OccurredAtUtc = clock.UtcNow });

        var chat = new ScriptedChatClient("Claude", _ => throw new InvalidOperationException("Must not be called when over budget"));
        var svc = new SeriesPlanningService(repo, new FixedScriptResolver(new ChatClientScriptGenerator(chat)),
            new KillSwitchGuard(repo, clock), new AiBudgetGuard(repo, clock), clock);

        var blocked = await svc.CreateAndPlanSeriesAsync(new CreateSeriesCommand(
            "Vidura Niti", null, ContentType.Mythology, "en-IN", 2,
            new DateOnly(2027, 1, 1), [new TimeOnly(10, 0)], GenerateScriptsImmediately: true));

        Assert.False(blocked.Succeeded);
        Assert.Contains("budget cap", blocked.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, chat.Calls);

        // Raise budget and verify spend is recorded on plan + script
        repo.Settings.DailyAiBudgetUsd = 2.00m;
        var okChat = new ScriptedChatClient("Claude", req =>
            req.Messages[0].Content!.Contains("Plan a ")
                ? new AgentChatResponse("Claude", "claude-haiku-4-5",
                    """[{"partNumber":1,"workingTitle":"Part 1","summary":"Sum","suggestedSourceNote":"BORI","traditionType":"CanonicalText"}]""",
                    [], 100, 100, 0.001m)
                : new AgentChatResponse("Claude", "claude-haiku-4-5",
                    """{"hookText":"H","storyText":"S","teaserOrLessonText":"L","captionTitle":"T","captionDescription":"D","hashtags":["#Vidura","#Mahabharata","#Shorts"],"sourceNote":"BORI","traditionType":"CanonicalText","scenes":[{"sceneIndex":1,"narrationSegment":"H","imagePrompt":"Epic court","motionPreset":"ZoomIn"}]}""",
                    [], 200, 200, 0.003m));

        var okSvc = new SeriesPlanningService(repo, new FixedScriptResolver(new ChatClientScriptGenerator(okChat)),
            new KillSwitchGuard(repo, clock), new AiBudgetGuard(repo, clock), clock);
        var okRes = await okSvc.CreateAndPlanSeriesAsync(new CreateSeriesCommand(
            "Vidura Niti", null, ContentType.Mythology, "en-IN", 1,
            new DateOnly(2027, 1, 1), [new TimeOnly(10, 0)], GenerateScriptsImmediately: true));

        Assert.True(okRes.Succeeded);
        Assert.Equal(3, repo.Ledger.Count); // original + plan + script
    }

    [Fact]
    public async Task PromptsAndHashtags_VaryByContentTypeAndTopic_WithoutMahabharataLeak()
    {
        var mock = new MockScriptGenerator();

        var cricket = await mock.GenerateScriptAsync(new ScriptDraftRequest(
            "Bumrah Yorkers", ContentType.Cricket, ContentLanguage.English, 1, 1, "T", "S", 50,
            ["Report: https://example.com/bumrah"]));
        var news = await mock.GenerateScriptAsync(new ScriptDraftRequest(
            "Metro Expansion", ContentType.IndiaNews, ContentLanguage.English, 1, 1, "T", "S", 50,
            ["Release: https://example.com/metro"]));
        var general = await mock.GenerateScriptAsync(new ScriptDraftRequest(
            "Morning Discipline", ContentType.GeneralStory, ContentLanguage.English, 1, 1, "T", "S", 50));

        Assert.Contains("#Cricket", cricket.Hashtags);
        Assert.Contains("#BumrahYorkers", cricket.Hashtags);
        Assert.DoesNotContain("#Mahabharata", cricket.Hashtags);
        Assert.Contains("NO broadcast footage", cricket.Scenes[0].ImagePrompt);

        Assert.Contains("#IndiaNews", news.Hashtags);
        Assert.Contains("#MetroExpansion", news.Hashtags);
        Assert.DoesNotContain("#Mahabharata", news.Hashtags);

        Assert.Contains("#Storytime", general.Hashtags);
        Assert.Contains("#MorningDiscipline", general.Hashtags);
        Assert.DoesNotContain("#Mahabharata", general.Hashtags);
    }

    [Fact]
    public void PublishRecoveryPolicy_HandlesStaleClaimedAndUploadingConservatively()
    {
        var now = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        // Fresh Claimed -> leave alone
        var fresh = new PublishTarget { Status = PublishStatus.Claimed, UpdatedAtUtc = now.AddMinutes(-2), AttemptCount = 0, MaxAttempts = 3 };
        Assert.Equal(StaleRecoveryAction.None, PublishRecoveryPolicy.EvaluateStaleTarget(fresh, now));

        // Stale Claimed without container ID and attempts remaining -> safe ResetToPending
        var claimedNoUpload = new PublishTarget { Status = PublishStatus.Claimed, UpdatedAtUtc = now.AddMinutes(-15), AttemptCount = 0, MaxAttempts = 3 };
        Assert.Equal(StaleRecoveryAction.ResetToPending, PublishRecoveryPolicy.EvaluateStaleTarget(claimedNoUpload, now));
        PublishRecoveryPolicy.ApplyRecovery(claimedNoUpload, StaleRecoveryAction.ResetToPending, now);
        Assert.Equal(PublishStatus.Pending, claimedNoUpload.Status);

        // Stale Claimed WITH external container ID -> MUST mark NeedsManualCheck
        var claimedWithContainer = new PublishTarget { Status = PublishStatus.Claimed, ExternalContainerId = "sess-1", UpdatedAtUtc = now.AddMinutes(-15), AttemptCount = 0, MaxAttempts = 3 };
        Assert.Equal(StaleRecoveryAction.MarkNeedsManualCheck, PublishRecoveryPolicy.EvaluateStaleTarget(claimedWithContainer, now));

        // Stale Uploading -> MUST mark NeedsManualCheck (upload may have succeeded!)
        var uploading = new PublishTarget { Status = PublishStatus.Uploading, UpdatedAtUtc = now.AddMinutes(-15), AttemptCount = 1, MaxAttempts = 3 };
        Assert.Equal(StaleRecoveryAction.MarkNeedsManualCheck, PublishRecoveryPolicy.EvaluateStaleTarget(uploading, now));
        PublishRecoveryPolicy.ApplyRecovery(uploading, StaleRecoveryAction.MarkNeedsManualCheck, now);
        Assert.Equal(PublishStatus.NeedsManualCheck, uploading.Status);
        Assert.Null(uploading.NextRetryUtc);

        // Stale Claimed with exhausted attempts -> NeedsManualCheck
        var exhausted = new PublishTarget { Status = PublishStatus.Claimed, UpdatedAtUtc = now.AddMinutes(-15), AttemptCount = 3, MaxAttempts = 3 };
        Assert.Equal(StaleRecoveryAction.MarkNeedsManualCheck, PublishRecoveryPolicy.EvaluateStaleTarget(exhausted, now));
    }
}
