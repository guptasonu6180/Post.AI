using System.Net.Http.Headers;
using System.Text.Json;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.YouTube;

public sealed class YouTubeAnalyticsProvider(HttpClient httpClient) : IAnalyticsProvider
{
    public string PlatformKey => PlatformKeys.YouTube;

    public async Task<AnalyticsSnapshotResult> GetVideoMetricsAsync(
        string externalPostId,
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        var startDate = DateTime.UtcNow.AddDays(-90).ToString("yyyy-MM-dd");
        var endDate = DateTime.UtcNow.ToString("yyyy-MM-dd");

        var url =
            "https://youtubeanalytics.googleapis.com/v2/reports" +
            "?ids=channel==MINE" +
            $"&startDate={startDate}&endDate={endDate}" +
            "&metrics=views,likes,comments,shares,estimatedMinutesWatched,averageViewPercentage" +
            $"&filters=video=={Uri.EscapeDataString(externalPostId)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);

        try
        {
            using var resp = await httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new(false, ErrorMessage: $"YouTube Analytics ({(int)resp.StatusCode}): {body}");

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("rows", out var rows) || rows.GetArrayLength() == 0)
                return new(true);

            var r = rows[0];
            return new(
                true,
                Views: r[0].GetInt64(),
                Likes: r[1].GetInt64(),
                Comments: r[2].GetInt64(),
                Shares: r[3].GetInt64(),
                WatchTimeSeconds: r[4].GetDouble() * 60.0,
                AverageViewPercentage: r[5].GetDouble());
        }
        catch (Exception ex)
        {
            return new(false, ErrorMessage: ex.Message);
        }
    }
}
