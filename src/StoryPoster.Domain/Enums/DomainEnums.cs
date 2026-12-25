namespace StoryPoster.Domain.Enums;

public enum ContentType
{
    Mythology = 0,
    Cricket = 1,
    IndiaNews = 2,
    GeneralStory = 3
}

public enum ContentLanguage
{
    English = 0,
    Hindi = 1
}

public enum SeriesStatus
{
    Draft = 0,
    Planning = 1,
    InProduction = 2,
    Ready = 3,
    Completed = 4,
    Archived = 5
}

public enum EpisodeApprovalStatus
{
    Draft = 0,
    ScriptGenerated = 1,
    AssetsGenerating = 2,
    ReadyForReview = 3,
    Approved = 4,
    Scheduled = 5,
    Rejected = 6,
    NeedsRegen = 7
}

public enum TraditionType
{
    NotApplicable = 0,
    CanonicalText = 1,
    FolkTradition = 2,
    Interpretation = 3
}

public enum AssetType
{
    Voiceover = 0,
    SceneImage = 1,
    SubtitlesAss = 2,
    Thumbnail = 3,
    FinalVideo = 4
}

public enum MotionPreset
{
    Static = 0,
    ZoomIn = 1,
    ZoomOut = 2,
    PanUp = 3,
    PanDown = 4,
    PanLeft = 5,
    PanRight = 6
}

public enum ApprovalAction
{
    Approved = 0,
    Rejected = 1,
    RevokedByEdit = 2,
    RegenRequested = 3
}

public enum SocialPlatform
{
    YouTube = 0,
    Instagram = 1,
    Facebook = 2
}

public enum PublishStatus
{
    Pending = 0,
    Claimed = 1,
    Uploading = 2,
    Processing = 3,
    Published = 4,
    Failed = 5,
    NeedsManualCheck = 6,
    Cancelled = 7
}

public enum GenerationStage
{
    Plan = 0,
    Script = 1,
    Voice = 2,
    Images = 3,
    Captions = 4,
    Render = 5
}

public enum JobExecutionStatus
{
    Queued = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    Cancelled = 4
}

public enum NotificationSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}
