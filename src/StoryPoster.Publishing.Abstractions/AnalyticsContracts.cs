namespace StoryPoster.Publishing.Abstractions;

public sealed record AnalyticsSnapshotResult(
    bool Succeeded,
    long Views = 0,
    long Likes = 0,
    long Comments = 0,
    long Shares = 0,
    double WatchTimeSeconds = 0,
    double AverageViewPercentage = 0,
    string? ErrorMessage = null);

public interface IAnalyticsProvider
{
    string PlatformKey { get; }

    Task<AnalyticsSnapshotResult> GetVideoMetricsAsync(
        string externalPostId,
        SocialAccountCredentials credentials,
        CancellationToken cancellationToken = default);
}
