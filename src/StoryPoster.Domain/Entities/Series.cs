using StoryPoster.Domain.Enums;

namespace StoryPoster.Domain.Entities;

public class Series
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Topic { get; set; } = string.Empty;
    public ContentType ContentType { get; set; } = ContentType.Mythology;
    public ContentLanguage Language { get; set; } = ContentLanguage.English;
    public string LanguageCode { get; set; } = "en-IN";
    public int PartCount { get; set; } = 3;
    public DateOnly StartDateLocal { get; set; }
    public string PostingTimesJson { get; set; } = "[\"10:00\",\"20:00\"]";
    public string TimeZoneId { get; set; } = "Asia/Kolkata";
    public string? DefaultVoiceId { get; set; }
    public string? DefaultStylePrompt { get; set; }
    public Guid? DefaultMusicTrackId { get; set; }
    public MusicTrack? DefaultMusicTrack { get; set; }
    public bool IsAiGenerated { get; set; } = true;
    public SeriesStatus Status { get; set; } = SeriesStatus.Draft;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<Episode> Episodes { get; set; } = [];
}
