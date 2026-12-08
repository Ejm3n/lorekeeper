using Lorekeeper.Core.Llm;

namespace Lorekeeper.Providers;

public static class ProviderNames
{
    public const string Anthropic = "anthropic";
    public const string OpenAI = "openai";

    public static string ForModel(string model) =>
        model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase) ? Anthropic
        : model.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) ? OpenAI
        : throw new LlmException($"Cannot tell the provider of model '{model}'.", isTransient: false);
}

/// <summary>An alias the game asks for, and the concrete model that serves it today.</summary>
public sealed class ModelRoute
{
    public string Alias { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>Overrides the effort the client asked for; null keeps the client's value.</summary>
    public ReasoningEffort? Effort { get; set; }
}

/// <summary>
/// Resolves model aliases ("npc-dialogue") to a concrete model and provider. Switching the model behind
/// an alias is a gateway config change, so a decision made from eval numbers ships without a game build.
/// </summary>
public sealed class RoutingLlmClient : ILlmClient
{
    private readonly IReadOnlyDictionary<string, ILlmClient> _providers;
    private readonly Dictionary<string, ModelRoute> _routes;
    private readonly bool _allowConcreteModels;

    /// <param name="allowConcreteModels">
    /// False on the public gateway: a client may only use the routes we price and budget for.
    /// True in evals, which compare concrete models.
    /// </param>
    public RoutingLlmClient(IReadOnlyDictionary<string, ILlmClient> providers, IEnumerable<ModelRoute> routes, bool allowConcreteModels)
    {
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
        _routes = (routes ?? throw new ArgumentNullException(nameof(routes))).ToDictionary(r => r.Alias, StringComparer.Ordinal);
        _allowConcreteModels = allowConcreteModels;
    }

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_routes.TryGetValue(request.Model, out var route))
        {
            request = request.WithModel(route.Model, route.Effort ?? request.Effort);
        }
        else if (!_allowConcreteModels)
        {
            throw new LlmException($"Unknown route '{request.Model}'.", isTransient: false);
        }

        var provider = ProviderNames.ForModel(request.Model);
        return _providers.TryGetValue(provider, out var client)
            ? client.CompleteAsync(request, cancellationToken)
            : throw new LlmException($"Provider '{provider}' is not configured (missing API key?).", isTransient: false);
    }
}
