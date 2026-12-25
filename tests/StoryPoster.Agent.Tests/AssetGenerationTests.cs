using System.Text;
using Microsoft.Extensions.Configuration;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Providers.AI;

namespace StoryPoster.Agent.Tests;

public class AssetGenerationTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }

    private sealed class InMemoryMediaStorage : IMediaStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            Files[key] = ms.ToArray();
            return key;
        }
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => Task.FromResult<Stream>(new MemoryStream(Files[key]));
        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(Files.ContainsKey(key));
        public Task DeleteAsync(string key, CancellationToken ct = default) { Files.Remove(key); return Task.CompletedTask; }
        public string? TryGetLocalPath(string key) => null;
        public Task<(Uri Url, DateTimeOffset ExpiresAtUtc)?> GetTemporaryPublicUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) =>
            Task.FromResult<(Uri Url, DateTimeOffset ExpiresAtUtc)?>(null);
    }

    private sealed class FakeAgentRepo : IAgentRepository
    {
        public AutomationSettings Settings { get; set; } = new() { Id = 1, ActiveVoiceProvider = "Mock", ActiveImageProvider = "Mock", DailyAiBudgetUsd = 2m, MonthlyAiBudgetUsd = 25m };
        public List<AiSpendLedger> Ledger { get; } = [];
        public Task<AutomationSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
        public Task SaveSettingsAsync(AutomationSettings s, CancellationToken ct = default) { Settings = s; return Task.CompletedTask; }
        public Task<decimal> GetSpendSumAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken ct = default) =>
            Task.FromResult(Ledger.Where(x => x.OccurredAtUtc >= f && x.OccurredAtUtc < t).Sum(x => x.EstimatedCostUsd));
        public Task AddSpendEntryAsync(AiSpendLedger entry, CancellationToken ct = default) { Ledger.Add(entry); return Task.CompletedTask; }
        public Task AddAgentRunAsync(AgentRun run, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAgentActionLogAsync(AgentActionLog log, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentRun>>([]);
        public Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentActionLog>>([]);
        public Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Series>>([]);
        public Task<Series?> GetSeriesWithDetailsAsync(Guid id, CancellationToken ct = default) => Task.FromResult<Series?>(null);
        public Task AddSeriesAsync(Series s, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(EpisodeApprovalStatus st, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Episode>>([]);
        public Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(PublishStatus? st = null, int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishTarget>>([]);
        public Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(int take = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<VideoAnalyticsSnapshot>>([]);
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeEpisodeRepo(Episode episode) : IStoryPosterRepository
    {
        public Task<Episode?> GetEpisodeWithDetailsAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult<Episode?>(episode.Id == id ? episode : null);
        public Task<Series?> GetSeriesWithEpisodesAsync(Guid id, CancellationToken ct = default) => Task.FromResult<Series?>(null);
        public Task<IReadOnlyList<SocialAccount>> GetEnabledSocialAccountsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SocialAccount>>([]);
        public Task<PublishTarget?> GetPublishTargetAsync(Guid eid, Guid aid, CancellationToken ct = default) => Task.FromResult<PublishTarget?>(null);
        public Task AddPublishTargetAsync(PublishTarget target, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static Episode CreateSampleEpisode()
    {
        var series = new Series { Title = "Vidura Niti", Language = ContentLanguage.English, ContentType = ContentType.Mythology };
        var ep = new Episode
        {
            SeriesId = series.Id,
            Series = series,
            PartNumber = 1,
            HookText = "A king refused to listen.",
            StoryText = "Vidura spoke clearly about dharma and pride.",
            TeaserOrLessonText = "Listen before ego blinds judgment.",
            CaptionTitle = "Vidura's Counsel Part 1",
            SourceNote = "BORI Critical Edition",
            TraditionType = TraditionType.CanonicalText
        };
        ep.RebuildFullNarration();
        ep.Scenes.Add(new EpisodeScene { EpisodeId = ep.Id, SceneIndex = 1, ImagePrompt = "Royal court at dusk" });
        ep.Scenes.Add(new EpisodeScene { EpisodeId = ep.Id, SceneIndex = 2, ImagePrompt = "Sage speaking calmly" });
        return ep;
    }

    [Fact]
    public async Task MockVoiceGenerator_ProducesValidWavHeader()
    {
        var gen = new MockVoiceGenerator();
        var res = await gen.GenerateAsync(new VoiceGenerationRequest("Vidura warned the king.", ContentLanguage.English, null));

        Assert.Equal("audio/wav", res.ContentType);
        Assert.True(res.DurationMs >= 3000);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(res.AudioBytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(res.AudioBytes, 8, 4));
    }

    [Fact]
    public async Task MockImageGenerator_ProducesValidPngSignatureAndVariesByPrompt()
    {
        var gen = new MockImageGenerator();
        var img1 = await gen.GenerateAsync(new ImageGenerationRequest("Golden sunrise over Hastinapura", null, 128, 224));
        var img2 = await gen.GenerateAsync(new ImageGenerationRequest("Dark storm at Kurukshetra", null, 128, 224));

        byte[] pngSig = [137, 80, 78, 71, 13, 10, 26, 10];
        Assert.Equal(pngSig, img1.ImageBytes[..8]);
        Assert.Equal(pngSig, img2.ImageBytes[..8]);
        Assert.False(img1.ImageBytes.SequenceEqual(img2.ImageBytes));
    }

    [Fact]
    public async Task AssetGenerationService_GeneratesAndVersionsPerSceneWithoutOverwritingOthers()
    {
        var ep = CreateSampleEpisode();
        var agentRepo = new FakeAgentRepo();
        var epRepo = new FakeEpisodeRepo(ep);
        var storage = new InMemoryMediaStorage();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        var emptyConfig = new ConfigurationBuilder().Build();

        var service = new AssetGenerationService(
            agentRepo, epRepo,
            new VoiceGeneratorResolver(new MockVoiceGenerator(), new AzureSpeechVoiceGenerator(new HttpClient(), emptyConfig)),
            new ImageGeneratorResolver(new MockImageGenerator(), new OpenAiImageGenerator(new HttpClient(), emptyConfig)),
            storage,
            new KillSwitchGuard(agentRepo, clock),
            new AiBudgetGuard(agentRepo, clock),
            clock);

        var first = await service.GenerateAllForEpisodeAsync(ep.Id, "owner");
        Assert.True(first.Succeeded);
        Assert.Equal(1, first.VoiceoversGenerated);
        Assert.Equal(2, first.ImagesGenerated);
        Assert.Equal(3, storage.Files.Count);

        var scene1 = ep.Scenes.First(s => s.SceneIndex == 1);
        var scene2 = ep.Scenes.First(s => s.SceneIndex == 2);
        var originalScene2AssetId = scene2.ActiveImageAssetId;
        var originalVoiceAsset = ep.Assets.Single(a => a.AssetType == AssetType.Voiceover);

        // Regenerate ONLY scene 1 image
        var regen = await service.RegenerateSceneImageAsync(ep.Id, scene1.Id, "owner");
        Assert.True(regen.Succeeded);

        var scene1Assets = ep.Assets.Where(a => a.SceneId == scene1.Id).OrderBy(a => a.Version).ToList();
        Assert.Equal(2, scene1Assets.Count);
        Assert.False(scene1Assets[0].IsActive);
        Assert.True(scene1Assets[1].IsActive);
        Assert.Equal(2, scene1Assets[1].Version);
        Assert.Equal(originalScene2AssetId, scene2.ActiveImageAssetId);
        Assert.True(originalVoiceAsset.IsActive);
    }

    [Fact]
    public async Task AssetGenerationService_WhenPaused_BlocksWithoutWritingFiles()
    {
        var ep = CreateSampleEpisode();
        var agentRepo = new FakeAgentRepo();
        agentRepo.Settings.IsAutomationPaused = true;
        var storage = new InMemoryMediaStorage();
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var emptyConfig = new ConfigurationBuilder().Build();

        var service = new AssetGenerationService(
            agentRepo, new FakeEpisodeRepo(ep),
            new VoiceGeneratorResolver(new MockVoiceGenerator(), new AzureSpeechVoiceGenerator(new HttpClient(), emptyConfig)),
            new ImageGeneratorResolver(new MockImageGenerator(), new OpenAiImageGenerator(new HttpClient(), emptyConfig)),
            storage,
            new KillSwitchGuard(agentRepo, clock),
            new AiBudgetGuard(agentRepo, clock),
            clock);

        var res = await service.GenerateAllForEpisodeAsync(ep.Id, "owner");
        Assert.False(res.Succeeded);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public void LiveResolvers_WithoutKeys_ThrowClearErrorInsteadOfSilentFallback()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var voiceResolver = new VoiceGeneratorResolver(new MockVoiceGenerator(), new AzureSpeechVoiceGenerator(new HttpClient(), emptyConfig));
        var imageResolver = new ImageGeneratorResolver(new MockImageGenerator(), new OpenAiImageGenerator(new HttpClient(), emptyConfig));

        Assert.Throws<InvalidOperationException>(() => voiceResolver.Resolve("AzureSpeech"));
        Assert.Throws<InvalidOperationException>(() => imageResolver.Resolve("OpenAI"));
    }
}
