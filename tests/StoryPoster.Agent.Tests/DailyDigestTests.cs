using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent.Tests;

public class DailyDigestTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }

    private sealed class FakeSender(string channel, bool configured = true) : IDigestSender
    {
        public string ChannelName => channel;
        public bool IsConfigured => configured;
        public List<DigestMessage> Sent { get; } = [];
        public Task<DigestSendResult> SendAsync(DigestMessage message, CancellationToken ct = default)
        {
            Sent.Add(message);
            return Task.FromResult(new DigestSendResult(true, channel));
        }
    }

    private sealed class FakeTokenStore : IActionLinkStore
    {
        public List<ActionLinkToken> Tokens { get; } = [];
        public Task AddTokensAsync(IReadOnlyList<ActionLinkToken> tokens, CancellationToken ct = default)
        {
            Tokens.AddRange(tokens);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRepo : IAgentRepository
    {
        public AutomationSettings Settings { get; set; } = new() { Id = 1, DigestChannel = DigestChannel.Both, DailyAiBudgetUsd = 2m, MonthlyAiBudgetUsd = 25m };
        public List<Episode> Episodes { get; } = [];
        public Task<AutomationSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
        public Task SaveSettingsAsync(AutomationSettings s, CancellationToken ct = default) { Settings = s; return Task.CompletedTask; }
        public Task<decimal> GetSpendSumAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken ct = default) => Task.FromResult(0.12m);
        public Task AddSpendEntryAsync(AiSpendLedger entry, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentRunAsync(AgentRun run, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentActionLogAsync(AgentActionLog log, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentRun>>([]);
        public Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentActionLog>>([]);
        public Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Series>>([]);
        public Task<Series?> GetSeriesWithDetailsAsync(Guid id, CancellationToken ct = default) => Task.FromResult<Series?>(null);
        public Task AddSeriesAsync(Series s, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(EpisodeApprovalStatus status, int take = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Episode>>(Episodes.Where(e => e.ApprovalStatus == status).ToList());
        public Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(PublishStatus? status = null, int take = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PublishTarget>>([]);
        public Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(int take = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VideoAnalyticsSnapshot>>([]);
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task SendDailyDigest_WhenPaused_SkipsAndCreatesNoTokens()
    {
        var repo = new FakeRepo();
        repo.Settings.IsAutomationPaused = true;
        var tokens = new FakeTokenStore();
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var email = new FakeSender("Email");

        var svc = new DailyDigestService(repo, tokens, new AiBudgetGuard(repo, clock), new KillSwitchGuard(repo, clock), [email], clock);
        var res = await svc.SendDailyDigestAsync("https://localhost:7106");

        Assert.False(res.Succeeded);
        Assert.NotNull(res.SkippedReason);
        Assert.Empty(tokens.Tokens);
        Assert.Empty(email.Sent);
    }

    [Fact]
    public async Task SendDailyDigest_CreatesHashedApproveRejectLinks_AndRoutesToBothChannels()
    {
        var repo = new FakeRepo();
        repo.Episodes.Add(new Episode
        {
            CaptionTitle = "Vidura Niti Part 1",
            PartNumber = 1,
            ApprovalStatus = EpisodeApprovalStatus.ReadyForReview,
            ScheduledLocalDateTime = new DateTime(2027, 1, 1, 10, 0, 0)
        });
        var tokens = new FakeTokenStore();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 25, 15, 30, 0, TimeSpan.Zero));
        var email = new FakeSender("Email");
        var tg = new FakeSender("Telegram");

        var svc = new DailyDigestService(repo, tokens, new AiBudgetGuard(repo, clock), new KillSwitchGuard(repo, clock), [email, tg], clock);
        var res = await svc.SendDailyDigestAsync("https://localhost:7106");

        Assert.True(res.Succeeded);
        Assert.Equal(2, res.ActionLinksCreated);
        Assert.Equal(2, tokens.Tokens.Count);
        Assert.Contains(tokens.Tokens, t => t.IntendedAction == ActionLinkIntent.Approve);
        Assert.Contains(tokens.Tokens, t => t.IntendedAction == ActionLinkIntent.Reject);
        Assert.All(tokens.Tokens, t => Assert.Equal(clock.UtcNow.AddHours(24), t.ExpiresAtUtc));
        Assert.Single(email.Sent);
        Assert.Single(tg.Sent);
        Assert.Contains("https://localhost:7106/action/", tg.Sent[0].PlainTextBody);
        Assert.Contains("https://localhost:7106/action/", email.Sent[0].HtmlBody);
        Assert.DoesNotContain(tokens.Tokens[0].TokenHash, tg.Sent[0].PlainTextBody); // raw token in link, hash in DB
    }

    [Fact]
    public async Task SendDailyDigest_WhenChannelUnconfigured_ReturnsGracefulFailure()
    {
        var repo = new FakeRepo { Settings = new AutomationSettings { Id = 1, DigestChannel = DigestChannel.Telegram } };
        var tokens = new FakeTokenStore();
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var tg = new FakeSender("Telegram", configured: false);

        var svc = new DailyDigestService(repo, tokens, new AiBudgetGuard(repo, clock), new KillSwitchGuard(repo, clock), [tg], clock);
        var res = await svc.SendDailyDigestAsync("https://localhost:7106");

        Assert.False(res.Succeeded);
        Assert.Single(res.Results);
        Assert.Contains("not configured", res.Results[0].ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }
}
