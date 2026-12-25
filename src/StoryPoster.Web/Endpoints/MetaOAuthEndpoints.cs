using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;
using StoryPoster.Publishing.Meta;

namespace StoryPoster.Web.Endpoints;

public static class MetaOAuthEndpoints
{
    private const string StateCookieName = "sp_meta_oauth_state";

    public static IEndpointRouteBuilder MapMetaOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/oauth/meta/start", (
            HttpContext http,
            MetaOAuthService oauth) =>
        {
            if (!oauth.IsConfigured)
                return Results.Redirect("/accounts?error=meta_not_configured");

            var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            http.Response.Cookies.Append(StateCookieName, state, new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10)
            });

            var redirectUri = $"{http.Request.Scheme}://{http.Request.Host}/oauth/meta/callback";
            return Results.Redirect(oauth.BuildAuthorizationUrl(redirectUri, state).ToString());
        }).RequireAuthorization();

        app.MapGet("/oauth/meta/callback", async (
            HttpContext http,
            MetaOAuthService oauth,
            StoryPosterDbContext db,
            ITokenProtector tokenProtector,
            CancellationToken cancellationToken) =>
        {
            var code = http.Request.Query["code"].ToString();
            var state = http.Request.Query["state"].ToString();
            var error = http.Request.Query["error"].ToString();

            var expectedState = http.Request.Cookies[StateCookieName];
            http.Response.Cookies.Delete(StateCookieName);

            if (!string.IsNullOrEmpty(error))
                return Results.Redirect($"/accounts?error={Uri.EscapeDataString(error)}");

            if (string.IsNullOrEmpty(state) || !string.Equals(state, expectedState, StringComparison.Ordinal))
                return Results.Redirect("/accounts?error=invalid_oauth_state");

            if (string.IsNullOrEmpty(code))
                return Results.Redirect("/accounts?error=missing_code");

            var redirectUri = $"{http.Request.Scheme}://{http.Request.Host}/oauth/meta/callback";
            var tokenRes = await oauth.ExchangeCodeForLongLivedTokenAsync(code, redirectUri, cancellationToken);
            if (!tokenRes.Succeeded || string.IsNullOrEmpty(tokenRes.AccessToken))
                return Results.Redirect($"/accounts?error={Uri.EscapeDataString(tokenRes.ErrorMessage ?? "meta_token_failed")}");

            var (ok, pages, pageErr) = await oauth.GetConnectedPagesAsync(tokenRes.AccessToken, cancellationToken);
            if (!ok)
                return Results.Redirect($"/accounts?error={Uri.EscapeDataString(pageErr ?? "meta_pages_failed")}");

            var defaultChannel = await db.Channels.OrderBy(c => c.CreatedAtUtc).FirstOrDefaultAsync(cancellationToken);
            var scopes = string.Join(",", MetaOAuthService.RequiredScopes);
            var added = 0;

            foreach (var page in pages)
            {
                await UpsertAccountAsync(db, tokenProtector, defaultChannel?.Id,
                    SocialPlatform.Facebook, page.PageId, page.PageName, page.PageAccessToken,
                    tokenRes.ExpiresAtUtc, scopes, cancellationToken);
                added++;

                if (!string.IsNullOrWhiteSpace(page.InstagramBusinessAccountId))
                {
                    await UpsertAccountAsync(db, tokenProtector, defaultChannel?.Id,
                        SocialPlatform.Instagram, page.InstagramBusinessAccountId,
                        string.IsNullOrWhiteSpace(page.InstagramUsername) ? page.PageName : $"@{page.InstagramUsername}",
                        page.PageAccessToken, tokenRes.ExpiresAtUtc, scopes, cancellationToken);
                    added++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            return Results.Redirect($"/accounts?connected=meta&count={added}");
        }).RequireAuthorization();

        return app;
    }

    private static async Task UpsertAccountAsync(
        StoryPosterDbContext db,
        ITokenProtector tokenProtector,
        Guid? channelId,
        SocialPlatform platform,
        string externalId,
        string displayName,
        string accessToken,
        DateTimeOffset? expiresAtUtc,
        string scopes,
        CancellationToken cancellationToken)
    {
        var existing = await db.SocialAccounts.FirstOrDefaultAsync(
            a => a.Platform == platform && a.ExternalAccountId == externalId,
            cancellationToken);

        if (existing is null)
        {
            db.SocialAccounts.Add(new SocialAccount
            {
                ChannelId = channelId,
                Platform = platform,
                ExternalAccountId = externalId,
                DisplayName = displayName,
                EncryptedAccessToken = tokenProtector.Protect(accessToken),
                TokenExpiresAtUtc = expiresAtUtc,
                ScopesGranted = scopes,
                IsEnabled = true,
                LastHealthCheckUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.DisplayName = displayName;
            existing.EncryptedAccessToken = tokenProtector.Protect(accessToken);
            existing.TokenExpiresAtUtc = expiresAtUtc;
            existing.ScopesGranted = scopes;
            existing.LastError = null;
            existing.IsEnabled = true;
            existing.LastHealthCheckUtc = DateTimeOffset.UtcNow;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }
    }
}
