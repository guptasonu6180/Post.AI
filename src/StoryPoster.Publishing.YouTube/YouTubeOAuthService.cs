using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace StoryPoster.Publishing.YouTube;

public sealed record YouTubeTokenResult(
    bool Succeeded,
    string? AccessToken = null,
    string? RefreshToken = null,
    DateTimeOffset? ExpiresAtUtc = null,
    string? Scopes = null,
    string? ErrorMessage = null);

public sealed record YouTubeChannelInfo(
    bool Succeeded,
    string? ChannelId = null,
    string? Title = null,
    string? ErrorMessage = null);

public sealed class YouTubeOAuthService(HttpClient httpClient, IConfiguration configuration)
{
    public const string UploadScope = "https://www.googleapis.com/auth/youtube.upload";
    public const string ReadOnlyScope = "https://www.googleapis.com/auth/youtube.readonly";
    public const string AnalyticsReadOnlyScope = "https://www.googleapis.com/auth/yt-analytics.readonly";

    public static readonly string[] RequiredScopes =
        [UploadScope, ReadOnlyScope, AnalyticsReadOnlyScope];

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    private string? ClientId => configuration["OAuth:YouTube:ClientId"];
    private string? ClientSecret => configuration["OAuth:YouTube:ClientSecret"];

    public Uri BuildAuthorizationUrl(string redirectUri, string state)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("YouTube OAuth is not configured. Set OAuth:YouTube:ClientId and OAuth:YouTube:ClientSecret via User Secrets.");

        var scope = string.Join(" ", RequiredScopes);
        var url =
            "https://accounts.google.com/o/oauth2/v2/auth" +
            $"?client_id={Uri.EscapeDataString(ClientId!)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            "&response_type=code" +
            $"&scope={Uri.EscapeDataString(scope)}" +
            "&access_type=offline" +
            "&prompt=consent" +
            $"&state={Uri.EscapeDataString(state)}";

        return new Uri(url);
    }

    public async Task<YouTubeTokenResult> ExchangeCodeAsync(
        string code,
        string redirectUri,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(false, ErrorMessage: "YouTube OAuth credentials are not configured.");

        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = ClientId!,
            ["client_secret"] = ClientSecret!,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code"
        };

        return await PostTokenRequestAsync(form, cancellationToken);
    }

    public async Task<YouTubeTokenResult> RefreshAccessTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(false, ErrorMessage: "YouTube OAuth credentials are not configured.");

        var form = new Dictionary<string, string>
        {
            ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId!,
            ["client_secret"] = ClientSecret!,
            ["grant_type"] = "refresh_token"
        };

        return await PostTokenRequestAsync(form, cancellationToken);
    }

    public async Task<YouTubeChannelInfo> GetMyChannelAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        using var req = new HttpRequestMessage(
            HttpMethod.Get,
            "https://www.googleapis.com/youtube/v3/channels?part=snippet&mine=true");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var resp = await httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
            return new(false, ErrorMessage: $"YouTube channels.list ({(int)resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
            return new(false, ErrorMessage: "No YouTube channel found on this Google account.");

        var first = items[0];
        var id = first.GetProperty("id").GetString();
        var title = first.GetProperty("snippet").GetProperty("title").GetString();
        return new(true, id, title);
    }

    private async Task<YouTubeTokenResult> PostTokenRequestAsync(
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        using var resp = await httpClient.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(form),
            cancellationToken);

        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
            return new(false, ErrorMessage: $"Google token endpoint ({(int)resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var access = root.GetProperty("access_token").GetString();
        var refresh = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600;
        var scope = root.TryGetProperty("scope", out var sc) ? sc.GetString() : null;

        return new(true, access, refresh, DateTimeOffset.UtcNow.AddSeconds(expiresIn), scope);
    }
}
