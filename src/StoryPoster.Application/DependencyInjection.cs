using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Application.Abstractions;
using StoryPoster.Application.Services;

namespace StoryPoster.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<EpisodeApprovalService>();
        return services;
    }
}
