using System.Security.Cryptography;
using System.Text;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Services;

public static class ContentHashCalculator
{
    public static string ComputeEpisodeHash(Episode episode)
    {
        var activeVideoHash = episode.Assets
            .Where(a => a.AssetType == AssetType.FinalVideo && a.IsActive)
            .OrderByDescending(a => a.Version)
            .Select(a => a.Sha256Hash ?? a.StorageKey)
            .FirstOrDefault() ?? string.Empty;

        var payload = string.Join("\n|\n",
            episode.HookText?.Trim() ?? string.Empty,
            episode.StoryText?.Trim() ?? string.Empty,
            episode.TeaserOrLessonText?.Trim() ?? string.Empty,
            episode.CaptionTitle?.Trim() ?? string.Empty,
            episode.CaptionDescription?.Trim() ?? string.Empty,
            episode.HashtagsJson?.Trim() ?? "[]",
            episode.SourceNote?.Trim() ?? string.Empty,
            ((int)episode.TraditionType).ToString(),
            episode.IsAiGenerated ? "1" : "0",
            activeVideoHash);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(bytes);
    }
}
