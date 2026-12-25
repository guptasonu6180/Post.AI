using StoryPoster.Domain.Enums;

namespace StoryPoster.Application.Abstractions;

public interface IMediaStorage
{
    Task<string> SaveAsync(string storageKey, Stream content, string contentType, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
    string? TryGetLocalPath(string storageKey);
    Task<(Uri Url, DateTimeOffset ExpiresAtUtc)?> GetTemporaryPublicUrlAsync(
        string storageKey,
        TimeSpan ttl,
        CancellationToken cancellationToken = default);
}

public interface ITokenProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedText);
}

public interface INotificationService
{
    Task NotifyAsync(
        NotificationSeverity severity,
        string title,
        string message,
        string? relatedEntityType = null,
        Guid? relatedEntityId = null,
        CancellationToken cancellationToken = default);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
