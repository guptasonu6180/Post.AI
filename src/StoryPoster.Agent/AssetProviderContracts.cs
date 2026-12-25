using StoryPoster.Application.Abstractions;

namespace StoryPoster.Agent;

public interface IScriptGeneratorResolver
{
    IScriptGenerator Resolve(string providerName);
    IReadOnlyList<(string ProviderName, bool IsConfigured, string DefaultModel, string SetupHint)> ListProviders();
}

public interface IVoiceGeneratorResolver
{
    IVoiceGenerator Resolve(string providerName);
    IReadOnlyList<(string ProviderName, bool IsConfigured, string SetupHint)> ListProviders();
}

public interface IImageGeneratorResolver
{
    IImageGenerator Resolve(string providerName);
    IReadOnlyList<(string ProviderName, bool IsConfigured, string SetupHint)> ListProviders();
}
