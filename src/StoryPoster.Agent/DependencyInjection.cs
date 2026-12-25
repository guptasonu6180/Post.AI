using Microsoft.Extensions.DependencyInjection;

namespace StoryPoster.Agent;

public static class DependencyInjection
{
    public static IServiceCollection AddAgent(this IServiceCollection services)
    {
        services.AddScoped<IKillSwitchGuard, KillSwitchGuard>();
        services.AddScoped<IAiBudgetGuard, AiBudgetGuard>();
        services.AddScoped<SeriesPlanningService>();
        services.AddScoped<AssetGenerationService>();
        services.AddScoped<VideoRenderService>();
        services.AddScoped<DailyDigestService>();
        services.AddScoped<WeeklyStrategyService>();
        services.AddScoped<AiManagerOrchestrator>();

        services.AddScoped<IAgentToolHandler, PlanSeriesToolHandler>();
        services.AddScoped<IAgentToolHandler, WriteScriptsToolHandler>();
        services.AddScoped<IAgentToolHandler, CreateVideosToolHandler>();
        services.AddScoped<IAgentToolHandler, FillApprovalQueueToolHandler>();
        services.AddScoped<IAgentToolHandler, ScheduleApprovedToolHandler>();
        services.AddScoped<IAgentToolHandler, CheckPublishingStatusToolHandler>();
        services.AddScoped<IAgentToolHandler, RetryFailuresToolHandler>();
        services.AddScoped<IAgentToolHandler, ReadAnalyticsToolHandler>();

        return services;
    }
}
