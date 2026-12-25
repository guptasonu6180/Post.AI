using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;
using StoryPoster.Infrastructure.Persistence;
using StoryPoster.Publishing.YouTube;

namespace StoryPoster.Web.Endpoints;

public static class YouTubeOAuthEndpoints
{
    private const string StateCookieName = "sp_yt_oauth_state";

    public static IEndpointRouteBuilder MapYouTubeOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/oauth/youtube/start", (
            HttpContext http,
            YouTubeOAuthService oauth) =>
        {
            if (!oauth.IsConfigured)
                return Results.Redirect("/accounts?error=youtube_not_configured");

            var state = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            http.Response.Cookies.Append(StateCookieName, state, new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10)
            });

            var redirectUri = $"{http.Request.Scheme}://{http.Request.Host}/oauth/youtube/callback";
            var authUrl = oauth.BuildAuthorizationUrl(redirectUri, state);
            return Results.Redirect(authUrl.ToString());
        }).RequireAuthorization();

        app.MapGet("/oauth/youtube/callback", async (
            HttpContext http,
            YouTubeOAuthService oauth,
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

            var redirectUri = $"{http.Request.Scheme}://{http.Request.Host}/oauth/youtube/callback";
            var tokens = await oauth.ExchangeCodeAsync(code, redirectUri, cancellationToken);
            if (!tokens.Succeeded || string.IsNullOrEmpty(tokens.AccessToken))
                return Results.Redirect($"/accounts?error={Uri.EscapeDataString(tokens.ErrorMessage ?? "token_exchange_failed")}");

            var channel = await oauth.GetMyChannelAsync(tokens.AccessToken, cancellationToken);
            if (!channel.Succeeded || string.IsNullOrEmpty(channel.ChannelId))
                return Results.Redirect($"/accounts?error={Uri.EscapeDataString(channel.ErrorMessage ?? "channel_lookup_failed")}");

            var existing = await db.SocialAccounts.FirstOrDefaultAsync(
                a => a.Platform == SocialPlatform.YouTube && a.ExternalAccountId == channel.ChannelId,
                cancellationToken);

            var defaultChannel = await db.Channels.OrderBy(c => c.CreatedAtUtc).FirstOrDefaultAsync(cancellationToken);

            if (existing is null)
            {
                existing = new SocialAccount
                {
                    ChannelId = defaultChannel?.Id,
                    Platform = SocialPlatform.YouTube,
                    ExternalAccountId = channel.ChannelId,
                    DisplayName = channel.Title ?? channel.ChannelId,
                    EncryptedAccessToken = tokenProtector.Protect(tokens.AccessToken),
                    EncryptedRefreshToken = string.IsNullOrEmpty(tokens.RefreshToken) ? null : tokenProtector.Protect(tokens.RefreshToken),
                    TokenExpiresAtUtc = tokens.ExpiresAtUtc,
                    ScopesGranted = tokens.Scopes,
                    IsEnabled = true,
                    LastHealthCheckUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };
                db.SocialAccounts.Add(existing);
            }
            else
            {
                existing.DisplayName = channel.Title ?? existing.DisplayName;
                existing.EncryptedAccessToken = tokenProtector.Protect(tokens.AccessToken);
                if (!string.IsNullOrEmpty(tokens.RefreshToken))
                    existing.EncryptedRefreshToken = tokenProtector.Protect(tokens.RefreshToken);
                existing.TokenExpiresAtUtc = tokens.ExpiresAtUtc;
                existing.ScopesGranted = tokens.Scopes;
                existing.LastError = null;
                existing.IsEnabled = true;
                existing.LastHealthCheckUtc = DateTimeOffset.UtcNow;
                existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }

            await db.SaveChangesAsync(cancellationToken);
            return Results.Redirect("/accounts?connected=youtube");
        }).RequireAuthorization();

        return app;
    }
}
