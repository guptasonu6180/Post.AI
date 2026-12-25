using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Infrastructure.Services;

public sealed class AgentRepository(StoryPosterDbContext dbContext) : IAgentRepository
{
    public async Task<AutomationSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await dbContext.AutomationSettings
            .FirstOrDefaultAsync(s => s.Id == AutomationSettings.SingletonId, cancellationToken);

        if (settings is not null)
            return settings;

        settings = new AutomationSettings { Id = AutomationSettings.SingletonId };
        dbContext.AutomationSettings.Add(settings);
        await dbContext.SaveChangesAsync(cancellationToken);
        return settings;
    }

    public async Task SaveSettingsAsync(AutomationSettings settings, CancellationToken cancellationToken = default)
    {
        if (dbContext.Entry(settings).State == EntityState.Detached)
            dbContext.AutomationSettings.Update(settings);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<decimal> GetSpendSumAsync(
        DateTimeOffset fromUtcInclusive,
        DateTimeOffset toUtcExclusive,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.AiSpendLedger
            .Where(x => x.OccurredAtUtc >= fromUtcInclusive && x.OccurredAtUtc < toUtcExclusive)
            .Select(x => (decimal?)x.EstimatedCostUsd)
            .SumAsync(cancellationToken) ?? 0m;
    }

    public async Task AddSpendEntryAsync(AiSpendLedger entry, CancellationToken cancellationToken = default) =>
        await dbContext.AiSpendLedger.AddAsync(entry, cancellationToken);

    public async Task AddAgentRunAsync(AgentRun run, CancellationToken cancellationToken = default) =>
        await dbContext.AgentRuns.AddAsync(run, cancellationToken);

    public async Task AddAgentActionLogAsync(AgentActionLog log, CancellationToken cancellationToken = default) =>
        await dbContext.AgentActionLogs.AddAsync(log, cancellationToken);

    public async Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int take = 20, CancellationToken cancellationToken = default) =>
        await dbContext.AgentRuns
            .OrderByDescending(r => r.StartedAtUtc)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AgentActionLog>> GetActionsForRunAsync(Guid agentRunId, CancellationToken cancellationToken = default) =>
        await dbContext.AgentActionLogs
            .Where(a => a.AgentRunId == agentRunId)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Series
            .Include(s => s.Episodes)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync(cancellationToken);

    public Task<Series?> GetSeriesWithDetailsAsync(Guid seriesId, CancellationToken cancellationToken = default) =>
        dbContext.Series
            .Include(s => s.Episodes.OrderBy(e => e.PartNumber))
                .ThenInclude(e => e.Scenes.OrderBy(sc => sc.SceneIndex))
            .Include(s => s.Episodes)
                .ThenInclude(e => e.Assets)
            .Include(s => s.Episodes)
                .ThenInclude(e => e.Sources)
            .FirstOrDefaultAsync(s => s.Id == seriesId, cancellationToken);

    public async Task AddSeriesAsync(Series series, CancellationToken cancellationToken = default) =>
        await dbContext.Series.AddAsync(series, cancellationToken);

    public async Task<IReadOnlyList<Episode>> GetEpisodesByStatusAsync(
        EpisodeApprovalStatus status,
        int take = 50,
        CancellationToken cancellationToken = default) =>
        await dbContext.Episodes
            .Include(e => e.Series)
            .Include(e => e.Assets)
            .Include(e => e.Sources)
            .Where(e => e.ApprovalStatus == status)
            .OrderBy(e => e.ScheduledUtc)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PublishTarget>> GetPublishTargetsAsync(
        PublishStatus? status = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.PublishTargets
            .Include(t => t.Episode)
            .Include(t => t.SocialAccount)
            .AsQueryable();

        if (status.HasValue)
            query = query.Where(t => t.Status == status.Value);

        return await query
            .OrderByDescending(t => t.ScheduledUtc)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<VideoAnalyticsSnapshot>> GetRecentAnalyticsAsync(
        int take = 50,
        CancellationToken cancellationToken = default) =>
        await dbContext.VideoAnalyticsSnapshots
            .OrderByDescending(s => s.CapturedAtUtc)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

public static class StoryPosterSeed
{
    public static async Task SeedDefaultsAsync(StoryPosterDbContext db, CancellationToken cancellationToken = default)
    {
        if (!await db.LanguageProfiles.AnyAsync(cancellationToken))
        {
            db.LanguageProfiles.AddRange(
                new LanguageProfile
                {
                    Code = "en-IN",
                    DisplayName = "English (India)",
                    DefaultVoiceId = "en-IN-PrabhatNeural",
                    CaptionFontFamily = "Noto Sans",
                    IsEnabled = true
                },
                new LanguageProfile
                {
                    Code = "hi-IN",
                    DisplayName = "Hindi (हिंदी)",
                    DefaultVoiceId = "hi-IN-MadhurNeural",
                    CaptionFontFamily = "Noto Sans Devanagari",
                    IsEnabled = true
                });
        }

        if (!await db.Channels.AnyAsync(cancellationToken))
        {
            db.Channels.Add(new Channel
            {
                Name = "Mahabharata Stories",
                Slug = "mahabharata-stories",
                DefaultLanguageCode = "en-IN",
                DefaultTimeZoneId = "Asia/Kolkata",
                DefaultPostingTimesJson = "[\"10:00\",\"20:00\"]",
                IsActive = true
            });
        }

        if (!await db.AutomationSettings.AnyAsync(s => s.Id == AutomationSettings.SingletonId, cancellationToken))
        {
            db.AutomationSettings.Add(new AutomationSettings
            {
                Id = AutomationSettings.SingletonId,
                IsAutomationPaused = false,
                DailyAiBudgetUsd = 2.00m,
                MonthlyAiBudgetUsd = 25.00m,
                ActiveAgentProvider = "Mock",
                ActiveAgentModel = "mock-manager-v1",
                MaxToolCallsPerRun = 12,
                DailyDigestTimeLocal = "21:00",
                DigestChannel = DigestChannel.Email
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
