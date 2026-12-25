using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Tests;

public class EpisodeApprovalTests
{
    private static Episode CreateReadyMythologyEpisode()
    {
        var ep = new Episode
        {
            SeriesId = Guid.NewGuid(),
            PartNumber = 1,
            HookText = "Before Kurukshetra, a single question changed everything.",
            StoryText = "Vidura warned Dhritarashtra about pride and attachment.",
            TeaserOrLessonText = "Wisdom begins when we listen without ego.",
            CaptionTitle = "Vidura's Warning — Part 1",
            CaptionDescription = "Lesson from the Mahabharata.",
            HashtagsJson = "[\"#Mahabharata\",\"#Wisdom\"]",
            SourceNote = "BORI Critical Edition, Udyoga Parva",
            TraditionType = TraditionType.CanonicalText,
            IsAiGenerated = true,
            ApprovalStatus = EpisodeApprovalStatus.ReadyForReview
        };

        ep.Assets.Add(new EpisodeAsset
        {
            EpisodeId = ep.Id,
            AssetType = AssetType.FinalVideo,
            ProviderName = "FFmpeg",
            StorageKey = "episodes/1/final.mp4",
            ContentType = "video/mp4",
            Sha256Hash = "abc123",
            Version = 1,
            IsActive = true
        });

        ep.RebuildFullNarration();
        return ep;
    }

    [Fact]
    public void Approve_MythologyWithSourceAndVideo_SucceedsAndRecordsAudit()
    {
        var ep = CreateReadyMythologyEpisode();
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        ep.Approve("owner-1", ContentType.Mythology, "Looks respectful and accurate", now);

        Assert.Equal(EpisodeApprovalStatus.Approved, ep.ApprovalStatus);
        Assert.Equal("owner-1", ep.ApprovedByUserId);
        Assert.NotNull(ep.ApprovedContentHash);
        Assert.True(ep.CanPublish(out _));
        Assert.Single(ep.Approvals);
        Assert.Equal(ApprovalAction.Approved, ep.Approvals.First().Action);
    }

    [Fact]
    public void CanApprove_MythologyWithoutSourceNote_ReturnsFalse()
    {
        var ep = CreateReadyMythologyEpisode();
        ep.SourceNote = null;

        Assert.False(ep.CanApprove(ContentType.Mythology, out var reason));
        Assert.Contains("source note", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CanApprove_WithoutFinalVideo_ReturnsFalse()
    {
        var ep = CreateReadyMythologyEpisode();
        ep.Assets.Clear();

        Assert.False(ep.CanApprove(ContentType.Mythology, out var reason));
        Assert.Contains("video", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CanApprove_CricketRequiresVerifiedSources()
    {
        var ep = CreateReadyMythologyEpisode();
        ep.TraditionType = TraditionType.NotApplicable;

        Assert.False(ep.CanApprove(ContentType.Cricket, out _));

        ep.Sources.Add(new EpisodeSource
        {
            EpisodeId = ep.Id,
            Title = "Official match scorecard",
            Url = "https://example.com/scorecard",
            VerifiedByUser = false
        });
        Assert.False(ep.CanApprove(ContentType.Cricket, out _));

        ep.Sources.First().VerifiedByUser = true;
        Assert.True(ep.CanApprove(ContentType.Cricket, out _));
    }

    [Fact]
    public void RevokeApprovalIfModified_InvalidatesApprovalOnTitleEdit()
    {
        var ep = CreateReadyMythologyEpisode();
        var now = DateTimeOffset.UtcNow;
        ep.Approve("owner-1", ContentType.Mythology, null, now);

        // Tamper with title
        ep.CaptionTitle = "Changed title after approval";

        Assert.False(ep.CanPublish(out var reason));
        Assert.Contains("changed", reason, StringComparison.OrdinalIgnoreCase);

        var revoked = ep.RevokeApprovalIfModified("owner-1", now.AddMinutes(5));
        Assert.True(revoked);
        Assert.Equal(EpisodeApprovalStatus.ReadyForReview, ep.ApprovalStatus);
        Assert.Null(ep.ApprovedContentHash);
        Assert.Contains(ep.Approvals, a => a.Action == ApprovalAction.RevokedByEdit);
    }
}
