using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Web.Endpoints;

public static class ActionLinkEndpoints
{
    /// <summary>
    /// Single-use expiring Approve/Reject endpoint for daily Email/Telegram digest links.
    /// Enforces Episode.CanApprove content rules even when clicked from a signed link.
    /// </summary>
    public static IEndpointRouteBuilder MapActionLinkEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/action/{token}", async (
            string token,
            StoryPosterDbContext db,
            IClock clock) =>
        {
            if (string.IsNullOrWhiteSpace(token))
                return Results.Content(RenderPage("Invalid Link", "No action token was provided."), "text/html");

            var hash = ActionLinkTokenHelper.HashToken(token);
            var link = await db.ActionLinkTokens
                .Include(x => x.Episode)
                    .ThenInclude(e => e.Series)
                .Include(x => x.Episode)
                    .ThenInclude(e => e.Assets)
                .Include(x => x.Episode)
                    .ThenInclude(e => e.Sources)
                .FirstOrDefaultAsync(x => x.TokenHash == hash);

            if (link is null)
                return Results.Content(RenderPage("Link Not Found", "This approve/reject link is invalid."), "text/html");

            var now = clock.UtcNow;
            if (!link.IsUsable(now))
                return Results.Content(RenderPage("Link Expired or Used", "This action link has already been used or expired."), "text/html");

            var ep = link.Episode;
            if (link.IntendedAction == ActionLinkIntent.Approve)
            {
                if (!ep.CanApprove(ep.Series.ContentType, out var reason))
                    return Results.Content(RenderPage("Cannot Approve Yet", reason ?? "Episode does not meet approval requirements."), "text/html");

                ep.Approve("owner-action-link", ep.Series.ContentType, "Approved via signed digest link", now);
                link.UsedAtUtc = now;
                await db.SaveChangesAsync();
                return Results.Content(RenderPage("Episode Approved", $"'{ep.CaptionTitle}' is approved and ready to schedule."), "text/html");
            }

            ep.Reject("owner-action-link", "Rejected via signed digest link", now);
            link.UsedAtUtc = now;
            await db.SaveChangesAsync();
            return Results.Content(RenderPage("Episode Rejected", $"'{ep.CaptionTitle}' was rejected and will not be scheduled."), "text/html");
        });

        return app;
    }

    private static string RenderPage(string heading, string body) =>
        $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head><meta charset="utf-8" /><title>{{System.Net.WebUtility.HtmlEncode(heading)}} — StoryPoster</title></head>
        <body style="font-family:Segoe UI,system-ui,sans-serif;background:#0f1117;color:#eef1f7;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px;">
          <div style="background:#171a23;border:1px solid #2b3242;border-radius:12px;padding:28px;max-width:440px;width:100%;">
            <h1 style="margin:0 0 10px;font-size:20px;color:#e09f3e;">{{System.Net.WebUtility.HtmlEncode(heading)}}</h1>
            <p style="margin:0 0 18px;color:#cbd5e1;line-height:1.5;">{{System.Net.WebUtility.HtmlEncode(body)}}</p>
            <a href="/" style="color:#e09f3e;text-decoration:none;font-weight:600;">Open StoryPoster Dashboard →</a>
          </div>
        </body>
        </html>
        """;
}
