using Anthropic;
using Lorekeeper.Core.Llm;
using OpenAI;

namespace Lorekeeper.Providers;

/// <summary>
/// Builds the vendor clients from environment keys. The one place keys are read, used by the gateway and the evals.
/// A provider without a key is simply absent; routing reports it on use.
/// </summary>
public static class ProviderClients
{
    public const string AnthropicKeyVariable = "ANTHROPIC_API_KEY";
    public const string OpenAIKeyVariable = "OPENAI_API_KEY";

    public static IReadOnlyDictionary<string, ILlmClient> FromEnvironment()
    {
        var clients = new Dictionary<string, ILlmClient>(StringComparer.Ordinal);

        var anthropicKey = Environment.GetEnvironmentVariable(AnthropicKeyVariable);
        if (!string.IsNullOrWhiteSpace(anthropicKey))
        {
            clients[ProviderNames.Anthropic] = new AnthropicLlmClient(new AnthropicClient { ApiKey = anthropicKey });
        }

        var openAIKey = Environment.GetEnvironmentVariable(OpenAIKeyVariable);
        if (!string.IsNullOrWhiteSpace(openAIKey))
        {
            clients[ProviderNames.OpenAI] = new OpenAILlmClient(new OpenAIClient(openAIKey));
        }

        return clients;
    }
}
