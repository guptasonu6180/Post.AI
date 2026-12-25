using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Web.Endpoints;

public sealed record ActionPreviewResult(
    bool Found,
    bool IsUsable,
    string? Heading,
    string? Message,
    string? EpisodeTitle = null,
    int? PartNumber = null,
    ActionLinkIntent? Intent = null,
    bool CanExecute = false,
    string? BlockReason = null);

public sealed record ActionExecuteResult(
    bool Succeeded,
    string Heading,
    string Message);

public sealed class ActionLinkProcessor(StoryPosterDbContext db, IClock clock)
{
    /// <summary>
    /// Read-only preview for GET /action/{token}. NEVER consumes the token or mutates Episode state.
    /// </summary>
    public async Task<ActionPreviewResult> PreviewAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new(false, false, "Invalid Link", "No action token was provided.");

        var hash = ActionLinkTokenHelper.HashToken(token);
        var link = await db.ActionLinkTokens
            .AsNoTracking()
            .Include(x => x.Episode)
                .ThenInclude(e => e.Series)
            .Include(x => x.Episode)
                .ThenInclude(e => e.Assets)
            .Include(x => x.Episode)
                .ThenInclude(e => e.Sources)
            .FirstOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);

        if (link is null)
            return new(false, false, "Link Not Found", "This approve/reject link is invalid.");

        var now = clock.UtcNow;
        if (!link.IsUsable(now))
            return new(true, false, "Link Expired or Used", "This action link has already been used or expired.");

        var ep = link.Episode;
        var canExecute = true;
        string? blockReason = null;
        if (link.IntendedAction == ActionLinkIntent.Approve)
            canExecute = ep.CanApprove(ep.Series.ContentType, out blockReason);

        return new(
            Found: true,
            IsUsable: true,
            Heading: $"Confirm {link.IntendedAction}",
            Message: $"Please confirm you want to {link.IntendedAction.ToString().ToLowerInvariant()} this episode.",
            EpisodeTitle: ep.CaptionTitle,
            PartNumber: ep.PartNumber,
            Intent: link.IntendedAction,
            CanExecute: canExecute,
            BlockReason: blockReason);
    }

    /// <summary>
    /// State-changing execution for POST /action/{token}. Consumes token once and enforces Episode.CanApprove.
    /// </summary>
    public async Task<ActionExecuteResult> ExecuteAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new(false, "Invalid Link", "No action token was provided.");

        var hash = ActionLinkTokenHelper.HashToken(token);
        var link = await db.ActionLinkTokens
            .Include(x => x.Episode)
                .ThenInclude(e => e.Series)
            .Include(x => x.Episode)
                .ThenInclude(e => e.Assets)
            .Include(x => x.Episode)
                .ThenInclude(e => e.Sources)
            .FirstOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);

        if (link is null)
            return new(false, "Link Not Found", "This approve/reject link is invalid.");

        var now = clock.UtcNow;
        if (!link.IsUsable(now))
            return new(false, "Link Expired or Used", "This action link has already been used or expired.");

        var ep = link.Episode;
        try
        {
            if (link.IntendedAction == ActionLinkIntent.Approve)
            {
                if (!ep.CanApprove(ep.Series.ContentType, out var reason))
                    return new(false, "Cannot Approve Yet", reason ?? "Episode does not meet approval requirements.");

                ep.Approve("owner-action-link", ep.Series.ContentType, "Approved via confirmed digest link", now);
                link.UsedAtUtc = now;
                await db.SaveChangesAsync(cancellationToken);
                return new(true, "Episode Approved", $"'{ep.CaptionTitle}' is approved and ready to schedule.");
            }

            ep.Reject("owner-action-link", "Rejected via confirmed digest link", now);
            link.UsedAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            return new(true, "Episode Rejected", $"'{ep.CaptionTitle}' was rejected and will not be scheduled.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(false, "Link Already Used", "This action link or episode was updated concurrently. Refresh the dashboard to see its current status.");
        }
    }
}

public static class ActionLinkEndpoints
{
    public static IEndpointRouteBuilder MapActionLinkEndpoints(this IEndpointRouteBuilder app)
    {
        // GET is strictly read-only so email/Telegram link scanners cannot consume tokens or approve/reject!
        app.MapGet("/action/{token}", async (
            string token,
            HttpContext http,
            IAntiforgery antiforgery,
            ActionLinkProcessor processor,
            CancellationToken cancellationToken) =>
        {
            var preview = await processor.PreviewAsync(token, cancellationToken);
            if (!preview.Found || !preview.IsUsable)
                return Results.Content(RenderResultPage(preview.Heading ?? "Invalid Link", preview.Message ?? ""), "text/html");

            var af = antiforgery.GetAndStoreTokens(http);
            return Results.Content(RenderConfirmPage(token, preview, af.FormFieldName, af.RequestToken ?? ""), "text/html");
        });

        // Only POST mutates episode approval state & consumes the single-use token.
        app.MapPost("/action/{token}", async (
            string token,
            HttpContext http,
            IAntiforgery antiforgery,
            ActionLinkProcessor processor,
            CancellationToken cancellationToken) =>
        {
            await antiforgery.ValidateRequestAsync(http);
            var result = await processor.ExecuteAsync(token, cancellationToken);
            return Results.Content(RenderResultPage(result.Heading, result.Message), "text/html");
        });

        return app;
    }

    private static string RenderConfirmPage(string token, ActionPreviewResult p, string afField, string afToken)
    {
        var actionLabel = p.Intent == ActionLinkIntent.Approve ? "Confirm Approve" : "Confirm Reject";
        var btnColor = p.Intent == ActionLinkIntent.Approve ? "#16a34a" : "#dc2626";
        var encodedToken = Uri.EscapeDataString(token);
        var disabledBlock = !p.CanExecute
            ? $"<div style='background:#7f1d1d44;border:1px solid #ef444466;padding:10px;border-radius:8px;margin-bottom:14px;color:#fecaca;'>{System.Net.WebUtility.HtmlEncode(p.BlockReason ?? "Cannot execute.")}</div>"
            : "";

        var buttonHtml = p.CanExecute
            ? $"<form method='post' action='/action/{encodedToken}'><input type='hidden' name='{System.Net.WebUtility.HtmlEncode(afField)}' value='{System.Net.WebUtility.HtmlEncode(afToken)}' /><button type='submit' style='background:{btnColor};color:#fff;border:none;border-radius:8px;padding:10px 18px;font-size:14px;font-weight:600;cursor:pointer;width:100%;'>{actionLabel}</button></form>"
            : "";

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8" /><title>{{System.Net.WebUtility.HtmlEncode(p.Heading)}} — StoryPoster</title></head>
            <body style="font-family:Segoe UI,system-ui,sans-serif;background:#0f1117;color:#eef1f7;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px;">
              <div style="background:#171a23;border:1px solid #2b3242;border-radius:12px;padding:28px;max-width:460px;width:100%;">
                <h1 style="margin:0 0 8px;font-size:20px;color:#e09f3e;">{{System.Net.WebUtility.HtmlEncode(p.Heading)}}</h1>
                <p style="margin:0 0 12px;color:#cbd5e1;"><strong>{{System.Net.WebUtility.HtmlEncode(p.EpisodeTitle)}}</strong> (Part {{p.PartNumber}})</p>
                <p style="margin:0 0 16px;color:#94a3b8;font-size:13px;">{{System.Net.WebUtility.HtmlEncode(p.Message)}} This link is single-use and only takes effect after you click the button below.</p>
                {{disabledBlock}}
                {{buttonHtml}}
                <p style="margin:16px 0 0;font-size:13px;"><a href="/" style="color:#e09f3e;text-decoration:none;">Cancel &amp; Open Dashboard →</a></p>
              </div>
            </body>
            </html>
            """;
    }

    private static string RenderResultPage(string heading, string body) =>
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
