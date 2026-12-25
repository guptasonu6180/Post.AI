using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Providers.AI;

public sealed class AgentChatClientResolver(IEnumerable<IAgentChatClient> clients) : IAgentChatClientResolver
{
    private readonly IReadOnlyList<IAgentChatClient> _clients = clients.ToList();

    public IAgentChatClient Resolve(string providerName) =>
        _clients.FirstOrDefault(c => string.Equals(c.ProviderName, providerName, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"Unknown AI Manager provider '{providerName}'. Valid options: {string.Join(", ", _clients.Select(c => c.ProviderName))}.");

    public IReadOnlyList<(string ProviderName, bool IsConfigured, string DefaultModel)> ListProviders() =>
        _clients.Select(c => (c.ProviderName, c.IsConfigured, c.DefaultModel)).ToList();
}

public sealed class ScriptGeneratorResolver(
    MockScriptGenerator mock,
    AnthropicClaudeChatClient claudeClient,
    GoogleGeminiChatClient geminiClient) : IScriptGeneratorResolver
{
    public IScriptGenerator Resolve(string providerName)
    {
        if (string.Equals(providerName, "Mock", StringComparison.OrdinalIgnoreCase))
            return mock;

        if (string.Equals(providerName, "Claude", StringComparison.OrdinalIgnoreCase))
        {
            if (!claudeClient.IsConfigured)
                throw new InvalidOperationException("Claude is selected for script generation, but 'AiProviders:Anthropic:ApiKey' is not configured. Add it via User Secrets or select Mock in Settings.");
            return new ClaudeScriptGenerator(claudeClient);
        }

        if (string.Equals(providerName, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            if (!geminiClient.IsConfigured)
                throw new InvalidOperationException("Gemini is selected for script generation, but 'AiProviders:Gemini:ApiKey' is not configured. Add it via User Secrets or select Mock in Settings.");
            return new GeminiScriptGenerator(geminiClient);
        }

        throw new InvalidOperationException($"Unknown script provider '{providerName}'. Valid options: Mock, Claude, Gemini.");
    }

    public IReadOnlyList<(string ProviderName, bool IsConfigured, string DefaultModel, string SetupHint)> ListProviders() =>
    [
        ("Mock", true, "mock-script-v2", "Free built-in deterministic script generator (no key needed)"),
        ("Claude", claudeClient.IsConfigured, claudeClient.DefaultModel, "AiProviders:Anthropic:ApiKey"),
        ("Gemini", geminiClient.IsConfigured, geminiClient.DefaultModel, "AiProviders:Gemini:ApiKey")
    ];
}

public sealed class VoiceGeneratorResolver(
    MockVoiceGenerator mock,
    AzureSpeechVoiceGenerator azure) : IVoiceGeneratorResolver
{
    public IVoiceGenerator Resolve(string providerName)
    {
        if (string.Equals(providerName, azure.ProviderName, StringComparison.OrdinalIgnoreCase))
        {
            if (!azure.IsConfigured)
                throw new InvalidOperationException("Azure Speech is selected in Settings, but 'AiProviders:AzureSpeech:Key' and 'AiProviders:AzureSpeech:Region' are not configured.");
            return azure;
        }
        if (string.Equals(providerName, "Mock", StringComparison.OrdinalIgnoreCase))
            return mock;

        throw new InvalidOperationException($"Unknown voice provider '{providerName}'. Valid options: Mock, AzureSpeech.");
    }

    public IReadOnlyList<(string ProviderName, bool IsConfigured, string SetupHint)> ListProviders() =>
    [
        (mock.ProviderName, true, "Free built-in PCM WAV synthesizer (no key needed)"),
        (azure.ProviderName, azure.IsConfigured, "AiProviders:AzureSpeech:Key & AiProviders:AzureSpeech:Region (500K chars/mo free)")
    ];
}

public sealed class ImageGeneratorResolver(
    MockImageGenerator mock,
    OpenAiImageGenerator openAi) : IImageGeneratorResolver
{
    public IImageGenerator Resolve(string providerName)
    {
        if (string.Equals(providerName, openAi.ProviderName, StringComparison.OrdinalIgnoreCase))
        {
            if (!openAi.IsConfigured)
                throw new InvalidOperationException("OpenAI Images is selected in Settings, but 'AiProviders:OpenAI:ApiKey' is not configured.");
            return openAi;
        }
        if (string.Equals(providerName, "Mock", StringComparison.OrdinalIgnoreCase))
            return mock;

        throw new InvalidOperationException($"Unknown image provider '{providerName}'. Valid options: Mock, OpenAI.");
    }

    public IReadOnlyList<(string ProviderName, bool IsConfigured, string SetupHint)> ListProviders() =>
    [
        (mock.ProviderName, true, "Free built-in vertical 9:16 PNG renderer (no key needed)"),
        (openAi.ProviderName, openAi.IsConfigured, "AiProviders:OpenAI:ApiKey")
    ];
}

public static class DependencyInjection
{
    public static IServiceCollection AddAiProviders(this IServiceCollection services)
    {
        services.AddSingleton<MockScriptGenerator>();
        services.AddSingleton<IScriptGenerator>(sp => sp.GetRequiredService<MockScriptGenerator>());
        services.AddTransient<IScriptGeneratorResolver, ScriptGeneratorResolver>();

        services.AddSingleton<IAgentChatClient, MockAgentChatClient>();
        services.AddHttpClient<AnthropicClaudeChatClient>();
        services.AddTransient<IAgentChatClient>(sp => sp.GetRequiredService<AnthropicClaudeChatClient>());
        services.AddHttpClient<GoogleGeminiChatClient>();
        services.AddTransient<IAgentChatClient>(sp => sp.GetRequiredService<GoogleGeminiChatClient>());
        services.AddTransient<IAgentChatClientResolver, AgentChatClientResolver>();

        services.AddSingleton<MockVoiceGenerator>();
        services.AddHttpClient<AzureSpeechVoiceGenerator>();
        services.AddTransient<IVoiceGeneratorResolver, VoiceGeneratorResolver>();

        services.AddSingleton<MockImageGenerator>();
        services.AddHttpClient<OpenAiImageGenerator>();
        services.AddTransient<IImageGeneratorResolver, ImageGeneratorResolver>();

        services.AddHttpClient<RssSourceResearcher>();
        services.AddTransient<ISourceResearcher>(sp => sp.GetRequiredService<RssSourceResearcher>());

        return services;
    }
}
