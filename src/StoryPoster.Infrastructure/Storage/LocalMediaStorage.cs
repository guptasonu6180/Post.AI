using Microsoft.Extensions.Options;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Infrastructure.Storage;

public sealed class MediaStorageOptions
{
    public string LocalRootPath { get; set; } = "App_Data/media";
}

public sealed class LocalMediaStorage : IMediaStorage
{
    private readonly string _rootPath;

    public LocalMediaStorage(IOptions<MediaStorageOptions> options)
    {
        _rootPath = Path.GetFullPath(options.Value.LocalRootPath);
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<string> SaveAsync(
        string storageKey,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        await content.CopyToAsync(fileStream, cancellationToken);
        return NormalizeKey(storageKey);
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Task.FromResult(stream);
    }

    public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        return Task.FromResult(File.Exists(fullPath));
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        if (File.Exists(fullPath))
            File.Delete(fullPath);

        return Task.CompletedTask;
    }

    public string? TryGetLocalPath(string storageKey) => ResolveSafePath(storageKey);

    public Task<(Uri Url, DateTimeOffset ExpiresAtUtc)?> GetTemporaryPublicUrlAsync(
        string storageKey,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        // Local disk storage cannot provide public HTTPS URLs for Meta Reels.
        // Phase 7 adds Cloudflare R2 / S3-compatible signed URL storage.
        return Task.FromResult<(Uri Url, DateTimeOffset ExpiresAtUtc)?>(null);
    }

    private string ResolveSafePath(string storageKey)
    {
        var normalized = NormalizeKey(storageKey).Replace('/', Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(_rootPath, normalized));

        if (!combined.StartsWith(_rootPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Storage key escapes root media directory.");

        return combined;
    }

    private static string NormalizeKey(string storageKey) =>
        storageKey.Trim().TrimStart('/', '\\').Replace('\\', '/');
}
