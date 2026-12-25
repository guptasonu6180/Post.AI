using Microsoft.EntityFrameworkCore;
using StoryPoster.Application.Abstractions;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Web.Endpoints;

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/media/{assetId:guid}", async (
            Guid assetId,
            StoryPosterDbContext db,
            IMediaStorage mediaStorage,
            CancellationToken cancellationToken) =>
        {
            var asset = await db.EpisodeAssets
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);

            if (asset is null)
                return Results.NotFound();

            if (!await mediaStorage.ExistsAsync(asset.StorageKey, cancellationToken))
                return Results.NotFound();

            var stream = await mediaStorage.OpenReadAsync(asset.StorageKey, cancellationToken);
            return Results.File(stream, asset.ContentType, enableRangeProcessing: true);
        }).RequireAuthorization();

        return app;
    }
}
