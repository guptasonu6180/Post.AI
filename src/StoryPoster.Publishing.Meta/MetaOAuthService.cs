using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace StoryPoster.Publishing.Meta;

public sealed record MetaTokenResult(
    bool Succeeded,
    string? AccessToken = null,
    DateTimeOffset? ExpiresAtUtc = null,
    string? ErrorMessage = null);

public sealed record MetaPageConnection(
    string PageId,
    string PageName,
    string PageAccessToken,
    string? InstagramBusinessAccountId,
    string? InstagramUsername);

public sealed class MetaOAuthService(HttpClient httpClient, IConfiguration configuration)
{
    public string GraphVersion => configuration["OAuth:Meta:GraphVersion"] ?? "v27.0";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);

    private string? AppId => configuration["OAuth:Meta:AppId"];
    private string? AppSecret => configuration["OAuth:Meta:AppSecret"];

    public static readonly string[] RequiredScopes =
    [
        "pages_show_list",
        "pages_read_engagement",
        "pages_manage_posts",
        "instagram_basic",
        "instagram_content_publish"
    ];

    public Uri BuildAuthorizationUrl(string redirectUri, string state)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Meta OAuth is not configured. Set OAuth:Meta:AppId and OAuth:Meta:AppSecret via User Secrets.");

        var scope = string.Join(",", RequiredScopes);
        var url =
            $"https://www.facebook.com/{GraphVersion}/dialog/oauth" +
            $"?client_id={Uri.EscapeDataString(AppId!)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&scope={Uri.EscapeDataString(scope)}" +
            "&response_type=code";

        return new Uri(url);
    }

    public async Task<MetaTokenResult> ExchangeCodeForLongLivedTokenAsync(
        string code,
        string redirectUri,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(false, ErrorMessage: "Meta OAuth credentials are not configured.");

        var shortUrl =
            $"https://graph.facebook.com/{GraphVersion}/oauth/access_token" +
            $"?client_id={Uri.EscapeDataString(AppId!)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&client_secret={Uri.EscapeDataString(AppSecret!)}" +
            $"&code={Uri.EscapeDataString(code)}";

        using var shortResp = await httpClient.GetAsync(shortUrl, cancellationToken);
        var shortBody = await shortResp.Content.ReadAsStringAsync(cancellationToken);
        if (!shortResp.IsSuccessStatusCode)
            return new(false, ErrorMessage: $"Meta code exchange ({(int)shortResp.StatusCode}): {shortBody}");

        using var shortDoc = JsonDocument.Parse(shortBody);
        var shortToken = shortDoc.RootElement.GetProperty("access_token").GetString()!;

        // Exchange short-lived user token for a 60-day long-lived token.
        var longUrl =
            $"https://graph.facebook.com/{GraphVersion}/oauth/access_token" +
            "?grant_type=fb_exchange_token" +
            $"&client_id={Uri.EscapeDataString(AppId!)}" +
            $"&client_secret={Uri.EscapeDataString(AppSecret!)}" +
            $"&fb_exchange_token={Uri.EscapeDataString(shortToken)}";

        using var longResp = await httpClient.GetAsync(longUrl, cancellationToken);
        var longBody = await longResp.Content.ReadAsStringAsync(cancellationToken);
        if (!longResp.IsSuccessStatusCode)
            return new(false, ErrorMessage: $"Meta long-lived token exchange ({(int)longResp.StatusCode}): {longBody}");

        using var longDoc = JsonDocument.Parse(longBody);
        var accessToken = longDoc.RootElement.GetProperty("access_token").GetString();
        var expiresIn = longDoc.RootElement.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 5184000;
        return new(true, accessToken, DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    public async Task<(bool Succeeded, IReadOnlyList<MetaPageConnection> Pages, string? ErrorMessage)> GetConnectedPagesAsync(
        string longLivedUserToken,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"https://graph.facebook.com/{GraphVersion}/me/accounts" +
            "?fields=id,name,access_token,instagram_business_account{id,username}" +
            $"&access_token={Uri.EscapeDataString(longLivedUserToken)}";

        using var resp = await httpClient.GetAsync(url, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
            return (false, [], $"Meta /me/accounts ({(int)resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var pages = new List<MetaPageConnection>();
        if (doc.RootElement.TryGetProperty("data", out var data))
        {
            foreach (var p in data.EnumerateArray())
            {
                string? igId = null;
                string? igUser = null;
                if (p.TryGetProperty("instagram_business_account", out var ig) && ig.ValueKind == JsonValueKind.Object)
                {
                    igId = ig.TryGetProperty("id", out var i) ? i.GetString() : null;
                    igUser = ig.TryGetProperty("username", out var u) ? u.GetString() : null;
                }

                pages.Add(new MetaPageConnection(
                    p.GetProperty("id").GetString() ?? "",
                    p.GetProperty("name").GetString() ?? "",
                    p.GetProperty("access_token").GetString() ?? "",
                    igId,
                    igUser));
            }
        }

        return (true, pages, null);
    }
}
