using Microsoft.Extensions.DependencyInjection;
using StoryPoster.Agent;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Providers.AI;

public sealed class AgentChatClientResolver(IEnumerable<IAgentChatClient> clients) : IAgentChatClientResolver
{
    private readonly IReadOnlyList<IAgentChatClient> _clients = clients.ToList();

    public IAgentChatClient Resolve(string providerName) =>
        _clients.FirstOrDefault(c => string.Equals(c.ProviderName, providerName, StringComparison.OrdinalIgnoreCase))
        ?? _clients.First(c => string.Equals(c.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<(string ProviderName, bool IsConfigured, string DefaultModel)> ListProviders() =>
        _clients.Select(c => (c.ProviderName, c.IsConfigured, c.DefaultModel)).ToList();
}

public static class DependencyInjection
{
    public static IServiceCollection AddAiProviders(this IServiceCollection services)
    {
        services.AddSingleton<IScriptGenerator, MockScriptGenerator>();

        services.AddSingleton<IAgentChatClient, MockAgentChatClient>();
        services.AddHttpClient<AnthropicClaudeChatClient>();
        services.AddTransient<IAgentChatClient>(sp => sp.GetRequiredService<AnthropicClaudeChatClient>());
        services.AddHttpClient<GoogleGeminiChatClient>();
        services.AddTransient<IAgentChatClient>(sp => sp.GetRequiredService<GoogleGeminiChatClient>());

        services.AddTransient<IAgentChatClientResolver, AgentChatClientResolver>();
        return services;
    }
}
