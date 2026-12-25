using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Domain.Entities;

namespace StoryPoster.Infrastructure.Persistence;

public class StoryPosterDbContext(DbContextOptions<StoryPosterDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IDataProtectionKeyContext
{
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<LanguageProfile> LanguageProfiles => Set<LanguageProfile>();
    public DbSet<AutomationSettings> AutomationSettings => Set<AutomationSettings>();
    public DbSet<AiSpendLedger> AiSpendLedger => Set<AiSpendLedger>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<AgentActionLog> AgentActionLogs => Set<AgentActionLog>();
    public DbSet<VideoAnalyticsSnapshot> VideoAnalyticsSnapshots => Set<VideoAnalyticsSnapshot>();
    public DbSet<WeeklyRecommendation> WeeklyRecommendations => Set<WeeklyRecommendation>();
    public DbSet<ActionLinkToken> ActionLinkTokens => Set<ActionLinkToken>();

    public DbSet<Series> Series => Set<Series>();
    public DbSet<Episode> Episodes => Set<Episode>();
    public DbSet<EpisodeScene> EpisodeScenes => Set<EpisodeScene>();
    public DbSet<EpisodeAsset> EpisodeAssets => Set<EpisodeAsset>();
    public DbSet<EpisodeSource> EpisodeSources => Set<EpisodeSource>();
    public DbSet<EpisodeApproval> EpisodeApprovals => Set<EpisodeApproval>();
    public DbSet<MusicTrack> MusicTracks => Set<MusicTrack>();
    public DbSet<SocialAccount> SocialAccounts => Set<SocialAccount>();
    public DbSet<PublishTarget> PublishTargets => Set<PublishTarget>();
    public DbSet<PublishAttempt> PublishAttempts => Set<PublishAttempt>();
    public DbSet<GenerationJobLog> GenerationJobLogs => Set<GenerationJobLog>();
    public DbSet<AppNotification> AppNotifications => Set<AppNotification>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Channel>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(150).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(100).IsRequired();
            e.Property(x => x.DefaultLanguageCode).HasMaxLength(20).IsRequired();
            e.Property(x => x.DefaultTimeZoneId).HasMaxLength(100).IsRequired();
            e.Property(x => x.DefaultPostingTimesJson).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
        });

        builder.Entity<LanguageProfile>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(x => x.DefaultVoiceId).HasMaxLength(120);
            e.Property(x => x.CaptionFontFamily).HasMaxLength(150).IsRequired();
        });

        builder.Entity<AutomationSettings>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.DailyAiBudgetUsd).HasPrecision(10, 4);
            e.Property(x => x.MonthlyAiBudgetUsd).HasPrecision(10, 4);
            e.Property(x => x.ActiveAgentProvider).HasMaxLength(50).IsRequired();
            e.Property(x => x.ActiveAgentModel).HasMaxLength(120).IsRequired();
            e.Property(x => x.ActiveScriptProvider).HasMaxLength(50).IsRequired().HasDefaultValue("Mock");
            e.Property(x => x.ActiveScriptModel).HasMaxLength(120).IsRequired().HasDefaultValue("mock-script-v1");
            e.Property(x => x.ActiveVoiceProvider).HasMaxLength(50).IsRequired().HasDefaultValue("Mock");
            e.Property(x => x.ActiveImageProvider).HasMaxLength(50).IsRequired().HasDefaultValue("Mock");
            e.Property(x => x.DefaultEnglishVoiceId).HasMaxLength(120).IsRequired().HasDefaultValue("en-IN-PrabhatNeural");
            e.Property(x => x.DefaultHindiVoiceId).HasMaxLength(120).IsRequired().HasDefaultValue("hi-IN-MadhurNeural");
            e.Property(x => x.DailyDigestTimeLocal).HasMaxLength(10).IsRequired();
            e.Property(x => x.PausedByUserId).HasMaxLength(450);
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        builder.Entity<AiSpendLedger>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ProviderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ModelName).HasMaxLength(150).IsRequired();
            e.Property(x => x.EstimatedCostUsd).HasPrecision(10, 6);
            e.HasIndex(x => x.OccurredAtUtc);
            e.HasIndex(x => new { x.Category, x.OccurredAtUtc });
        });

        builder.Entity<AgentRun>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.GoalPrompt).HasMaxLength(2000).IsRequired();
            e.Property(x => x.ProviderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ModelName).HasMaxLength(150).IsRequired();
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.ErrorMessage).HasMaxLength(2000);
            e.Property(x => x.TotalCostUsd).HasPrecision(10, 6);
            e.HasIndex(x => x.StartedAtUtc);
        });

        builder.Entity<AgentActionLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ToolName).HasMaxLength(100).IsRequired();
            e.Property(x => x.BlockedReason).HasMaxLength(1000);
            e.HasOne(x => x.AgentRun)
                .WithMany(r => r.Actions)
                .HasForeignKey(x => x.AgentRunId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.AgentRunId, x.CreatedAtUtc });
        });

        builder.Entity<VideoAnalyticsSnapshot>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.PublishTarget)
                .WithMany()
                .HasForeignKey(x => x.PublishTargetId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.PublishTargetId, x.CapturedAtUtc });
        });

        builder.Entity<WeeklyRecommendation>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Rationale).HasMaxLength(4000).IsRequired();
            e.HasOne(x => x.Channel)
                .WithMany(c => c.WeeklyRecommendations)
                .HasForeignKey(x => x.ChannelId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.WeekStartLocal);
        });

        builder.Entity<ActionLinkToken>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasOne(x => x.Episode)
                .WithMany()
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.EpisodeId, x.ExpiresAtUtc });
        });

        builder.Entity<Series>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Topic).HasMaxLength(500).IsRequired();
            e.Property(x => x.LanguageCode).HasMaxLength(20).IsRequired().HasDefaultValue("en-IN");
            e.Property(x => x.PostingTimesJson).HasMaxLength(200).IsRequired();
            e.Property(x => x.TimeZoneId).HasMaxLength(100).IsRequired();
            e.Property(x => x.DefaultVoiceId).HasMaxLength(120);
            e.Property(x => x.DefaultStylePrompt).HasMaxLength(1000);

            e.HasOne(x => x.Channel)
                .WithMany(c => c.Series)
                .HasForeignKey(x => x.ChannelId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(x => x.DefaultMusicTrack)
                .WithMany()
                .HasForeignKey(x => x.DefaultMusicTrackId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => x.Status);
        });

        builder.Entity<Episode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CaptionTitle).HasMaxLength(200).IsRequired();
            e.Property(x => x.CaptionDescription).HasMaxLength(2200).IsRequired();
            e.Property(x => x.HashtagsJson).HasMaxLength(1000).IsRequired();
            e.Property(x => x.SourceNote).HasMaxLength(500);
            e.Property(x => x.ApprovedByUserId).HasMaxLength(450);
            e.Property(x => x.ApprovedContentHash).HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Series)
                .WithMany(s => s.Episodes)
                .HasForeignKey(x => x.SeriesId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.MusicTrack)
                .WithMany()
                .HasForeignKey(x => x.MusicTrackId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => new { x.SeriesId, x.PartNumber }).IsUnique();
            e.HasIndex(x => new { x.ApprovalStatus, x.ScheduledUtc });
        });

        builder.Entity<EpisodeScene>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ImagePrompt).HasMaxLength(2000).IsRequired();

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.Scenes)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.ActiveImageAsset)
                .WithMany()
                .HasForeignKey(x => x.ActiveImageAssetId)
                .OnDelete(DeleteBehavior.NoAction);

            e.HasIndex(x => new { x.EpisodeId, x.SceneIndex }).IsUnique();
        });

        builder.Entity<EpisodeAsset>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ProviderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ModelName).HasMaxLength(150);
            e.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            e.Property(x => x.Sha256Hash).HasMaxLength(64);

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.Assets)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.EpisodeId, x.AssetType, x.IsActive });
        });

        builder.Entity<EpisodeSource>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Url).HasMaxLength(1000).IsRequired();
            e.Property(x => x.Publisher).HasMaxLength(200);
            e.Property(x => x.ExcerptNote).HasMaxLength(1500);

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.Sources)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EpisodeApproval>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.ReviewerUserId).HasMaxLength(450).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(1000);

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.Approvals)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.EpisodeId, x.CreatedAtUtc });
        });

        builder.Entity<MusicTrack>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Mood).HasMaxLength(100);
            e.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
            e.Property(x => x.LicenseType).HasMaxLength(150).IsRequired();
            e.Property(x => x.LicenseUrl).HasMaxLength(1000);
            e.Property(x => x.AttributionText).HasMaxLength(500);
        });

        builder.Entity<SocialAccount>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.ExternalAccountId).HasMaxLength(200).IsRequired();
            e.Property(x => x.EncryptedAccessToken).IsRequired();
            e.Property(x => x.ScopesGranted).HasMaxLength(1000);
            e.Property(x => x.LastError).HasMaxLength(1000);

            e.HasOne(x => x.Channel)
                .WithMany(c => c.SocialAccounts)
                .HasForeignKey(x => x.ChannelId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => new { x.Platform, x.ExternalAccountId }).IsUnique();
        });

        builder.Entity<PublishTarget>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.ExternalContainerId).HasMaxLength(200);
            e.Property(x => x.ExternalPostId).HasMaxLength(200);
            e.Property(x => x.ExternalPostUrl).HasMaxLength(1000);
            e.Property(x => x.LastErrorCode).HasMaxLength(100);
            e.Property(x => x.LastErrorMessage).HasMaxLength(2000);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.PublishTargets)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.SocialAccount)
                .WithMany(a => a.PublishTargets)
                .HasForeignKey(x => x.SocialAccountId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => new { x.EpisodeId, x.SocialAccountId }).IsUnique();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.Status, x.ScheduledUtc });
        });

        builder.Entity<PublishAttempt>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Outcome).HasMaxLength(100).IsRequired();
            e.Property(x => x.ResponseSummary).HasMaxLength(2000);
            e.Property(x => x.ErrorDetail).HasMaxLength(4000);

            e.HasOne(x => x.PublishTarget)
                .WithMany(t => t.Attempts)
                .HasForeignKey(x => x.PublishTargetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<GenerationJobLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ProviderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.EstimatedCostUsd).HasPrecision(10, 5);
            e.Property(x => x.HangfireJobId).HasMaxLength(100);
            e.Property(x => x.ErrorDetail).HasMaxLength(4000);

            e.HasOne(x => x.Episode)
                .WithMany(ep => ep.JobLogs)
                .HasForeignKey(x => x.EpisodeId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => x.CreatedAtUtc);
        });

        builder.Entity<AppNotification>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            e.Property(x => x.RelatedEntityType).HasMaxLength(100);

            e.HasIndex(x => new { x.IsRead, x.CreatedAtUtc });
        });
    }
}
