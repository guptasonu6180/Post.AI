namespace StoryPoster.Domain.Enums;

public enum AiSpendCategory
{
    Agent = 0,
    Script = 1,
    Voice = 2,
    Image = 3,
    Research = 4
}

public enum AgentRunTrigger
{
    Manual = 0,
    DailyJob = 1,
    WeeklyStrategy = 2
}

public enum AgentRunStatus
{
    Running = 0,
    Completed = 1,
    Paused = 2,
    BlockedByBudget = 3,
    Failed = 4
}

public enum AgentActionOutcome
{
    Succeeded = 0,
    Blocked = 1,
    Failed = 2
}

public enum DigestChannel
{
    None = 0,
    Email = 1,
    Telegram = 2,
    Both = 3
}

public enum RecommendationStatus
{
    New = 0,
    Accepted = 1,
    Dismissed = 2
}

public enum ActionLinkIntent
{
    Approve = 0,
    Reject = 1
}
