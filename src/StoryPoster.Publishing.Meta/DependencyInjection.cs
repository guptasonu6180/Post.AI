using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Publishing.Abstractions;

namespace StoryPoster.Publishing.Meta;

public static class DependencyInjection
{
    public static IServiceCollection AddMetaPublishers(this IServiceCollection services)
    {
        services.AddHttpClient<MetaOAuthService>();
        services.AddHttpClient<InstagramReelsPublisher>();
        services.AddTransient<ISocialPublisher>(sp => sp.GetRequiredService<InstagramReelsPublisher>());
        services.AddHttpClient<FacebookReelsPublisher>();
        services.AddTransient<ISocialPublisher>(sp => sp.GetRequiredService<FacebookReelsPublisher>());
        return services;
    }
}
