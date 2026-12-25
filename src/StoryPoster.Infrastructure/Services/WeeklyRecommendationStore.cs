using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Infrastructure.Services;

public sealed class WeeklyRecommendationStore(IDbContextFactory<StoryPosterDbContext> dbFactory) : IWeeklyRecommendationStore
{
    public async Task AddAsync(WeeklyRecommendation recommendation, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.WeeklyRecommendations.Add(recommendation);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WeeklyRecommendation>> GetRecentAsync(int take = 10, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.WeeklyRecommendations
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task UpdateStatusAsync(Guid id, RecommendationStatus status, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var item = await db.WeeklyRecommendations.FindAsync([id], cancellationToken);
        if (item is not null)
        {
            item.Status = status;
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
