using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Providers.AI;

namespace StoryPoster.Agent.Tests;

public class Phase8StrategyAndResearchTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }

    private sealed class FakeRecStore : IWeeklyRecommendationStore
    {
        public List<WeeklyRecommendation> Items { get; } = [];
        public Task AddAsync(WeeklyRecommendation r, CancellationToken ct = default) { Items.Add(r); return Task.CompletedTask; }
        public Task<IReadOnlyList<WeeklyRecommendation>> GetRecentAsync(int take = 10, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WeeklyRecommendation>>(Items);
        public Task UpdateStatusAsync(Guid id, RecommendationStatus status, CancellationToken ct = default)
        {
            var found = Items.FirstOrDefault(x => x.Id == id);
            if (found is not null) found.Status = status;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAgentRepo : IAgentRepository
    {
        public AutomationSettings Settings { get; set; } = new() { Id = 1, ActiveAgentProvider = "Mock", DailyAiBudgetUsd = 2m, MonthlyAiBudgetUsd = 25m };
        public Task<AutomationSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
        public Task SaveSettingsAsync(AutomationSettings s, CancellationToken ct = default) { Settings = s; return Task.CompletedTask; }
        public Task<decimal> GetSpendSumAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken ct = default) => Task.FromResult(0m);
        public Task AddSpendEntryAsync(AiSpendLedger entry, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentRunAsync(AgentRun run, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentActionLogAsync(AgentActionLog log, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentRun>>([]);
        public Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentActionLog>>([]);
        public Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Series>>([]);
        public Task<Series?> GetSeriesWithDetailsAsync(Guid id, CancellationToken ct = default) => Task.FromResult<Series?>(null);
        public Task AddSeriesAsync(Series s, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(EpisodeApprovalStatus status, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Episode>>([]);
        public Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(PublishStatus? status = null, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishTarget>>([]);
        public Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<VideoAnalyticsSnapshot>>([]);
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class MockResolver : IAgentChatClientResolver
    {
        private readonly IAgentChatClient _mock = new MockAgentChatClient();
        public IAgentChatClient Resolve(string providerName) => _mock;
        public IReadOnlyList<(string, bool, string)> ListProviders() => [("Mock", true, "mock-manager-v1")];
    }

    [Fact]
    public void RssParser_ExtractsMatchingHeadlinesAndSkipsInvalidSchemes()
    {
        const string xml = """
            <rss version="2.0"><channel>
              <title>Test Cricket Feed</title>
              <item>
                <title>India clinch thrilling Test series</title>
                <link>https://example.com/india-win</link>
                <description><![CDATA[<p>Full match report from official scorecard.</p>]]></description>
                <pubDate>Fri, 25 Dec 2026 04:00:00 GMT</pubDate>
              </item>
              <item>
                <title>Unsafe link item for India</title>
                <link>javascript:alert(1)</link>
                <description>Should be ignored</description>
              </item>
              <item>
                <title>Unrelated tennis match</title>
                <link>https://example.com/tennis</link>
                <description>Not matching keyword</description>
              </item>
            </channel></rss>
            """;

        var items = RssSourceResearcher.ParseFeedXml(xml, "https://example.com/rss", ["india"], maxResults: 5);

        Assert.Single(items);
        Assert.Equal("https://example.com/india-win", items[0].Url);
        Assert.Equal("Test Cricket Feed", items[0].Publisher);
        Assert.DoesNotContain("<p>", items[0].ExcerptNote);
    }

    [Fact]
    public async Task WeeklyStrategyService_WhenPaused_SkipsWithoutSaving()
    {
        var repo = new FakeAgentRepo();
        repo.Settings.IsAutomationPaused = true;
        var store = new FakeRecStore();
        var clock = new FakeClock(DateTimeOffset.UtcNow);

        var svc = new WeeklyStrategyService(repo, store, new MockResolver(), new KillSwitchGuard(repo, clock), new AiBudgetGuard(repo, clock), clock);
        var res = await svc.GenerateWeeklyRecommendationsAsync();

        Assert.False(res.Succeeded);
        Assert.Empty(store.Items);
    }

    [Fact]
    public async Task WeeklyStrategyService_MockMode_CreatesRecommendationWithIstTimes()
    {
        var repo = new FakeAgentRepo();
        var store = new FakeRecStore();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));

        var svc = new WeeklyStrategyService(repo, store, new MockResolver(), new KillSwitchGuard(repo, clock), new AiBudgetGuard(repo, clock), clock);
        var res = await svc.GenerateWeeklyRecommendationsAsync();

        Assert.True(res.Succeeded);
        Assert.Single(store.Items);
        Assert.Contains("10:00", store.Items[0].SuggestedPostingTimesJson);
        Assert.Contains("20:00", store.Items[0].SuggestedPostingTimesJson);
        Assert.Equal(RecommendationStatus.New, store.Items[0].Status);
    }
}
