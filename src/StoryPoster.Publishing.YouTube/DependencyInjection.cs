using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.YouTube;

public static class DependencyInjection
{
    public static IServiceCollection AddYouTubePublisher(this IServiceCollection services)
    {
        services.AddHttpClient<YouTubeOAuthService>();
        services.AddHttpClient<YouTubeShortsPublisher>();
        services.AddTransient<ISocialPublisher>(sp => sp.GetRequiredService<YouTubeShortsPublisher>());
        services.AddHttpClient<YouTubeAnalyticsProvider>();
        services.AddTransient<IAnalyticsProvider>(sp => sp.GetRequiredService<YouTubeAnalyticsProvider>());
        return services;
    }
}
