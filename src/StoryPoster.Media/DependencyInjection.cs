using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace StoryPoster.Media;

public static class DependencyInjection
{
    public static IServiceCollection AddMediaPipeline(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FfmpegOptions>(opts =>
        {
            var section = configuration.GetSection("MediaStorage");
            if (!string.IsNullOrWhiteSpace(section["FfmpegPath"]))
                opts.FfmpegPath = section["FfmpegPath"]!;
            if (!string.IsNullOrWhiteSpace(section["FfprobePath"]))
                opts.FfprobePath = section["FfprobePath"]!;
            if (!string.IsNullOrWhiteSpace(section["FontsDirectory"]))
                opts.FontsDirectory = section["FontsDirectory"]!;
            if (int.TryParse(section["RenderTimeoutSeconds"], out var timeout))
                opts.RenderTimeoutSeconds = timeout;
            if (double.TryParse(section["BackgroundMusicVolume"], out var vol))
                opts.BackgroundMusicVolume = vol;
        });
        services.AddSingleton<IVideoRenderer, FfmpegVideoRenderer>();
        return services;
    }
}
