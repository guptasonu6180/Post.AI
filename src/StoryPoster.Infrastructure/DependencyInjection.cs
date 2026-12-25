using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;
using StoryPoster.Infrastructure.Persistence;
using StoryPoster.Infrastructure.Security;
using StoryPoster.Infrastructure.Services;
using StoryPoster.Infrastructure.Storage;

namespace StoryPoster.Infrastructure;

public static class DependencyInjection
{
    public const string DefaultConnectionName = "DefaultConnection";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(DefaultConnectionName)
            ?? throw new InvalidOperationException($"Connection string '{DefaultConnectionName}' is not configured.");

        services.AddDbContextFactory<StoryPosterDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(StoryPosterDbContext).Assembly.FullName);
                sql.EnableRetryOnFailure(maxRetryCount: 3);
            }));

        services.AddScoped(sp =>
            sp.GetRequiredService<IDbContextFactory<StoryPosterDbContext>>().CreateDbContext());

        services.AddDataProtection()
            .SetApplicationName("StoryPoster")
            .PersistKeysToDbContext<StoryPosterDbContext>();

        services.Configure<MediaStorageOptions>(configuration.GetSection("MediaStorage"));

        services.AddSingleton<ITokenProtector, DataProtectionTokenProtector>();
        services.AddSingleton<LocalMediaStorage>();
        services.AddHttpClient<CloudflareR2MediaStorage>();
        services.AddTransient<IMediaStorage>(sp => sp.GetRequiredService<CloudflareR2MediaStorage>());
        services.AddScoped<INotificationService, DatabaseNotificationService>();
        services.AddScoped<IStoryPosterRepository, StoryPosterRepository>();
        services.AddScoped<IAgentRepository, AgentRepository>();
        services.AddScoped<IActionLinkStore, ActionLinkStore>();
        services.AddScoped<IWeeklyRecommendationStore, WeeklyRecommendationStore>();
        services.AddScoped<IDigestSender, SmtpEmailDigestSender>();
        services.AddHttpClient<TelegramDigestSender>();
        services.AddTransient<IDigestSender>(sp => sp.GetRequiredService<TelegramDigestSender>());
        services.AddScoped<IDashboardQueries, DashboardQueries>();

        return services;
    }
}
