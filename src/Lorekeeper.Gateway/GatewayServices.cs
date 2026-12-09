using System.Globalization;
using System.Threading.RateLimiting;
using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Llm;
using Lorekeeper.Providers;
using Lorekeeper.Wire.Content;
using Lorekeeper.Wire.Http;
using Lorekeeper.Wire.Json;

namespace Lorekeeper.Gateway;

/// <summary>The vendor clients by provider name ("anthropic", "openai"); a provider without a key is absent.</summary>
public sealed record VendorClients(IReadOnlyDictionary<string, ILlmClient> ByProvider);

/// <summary>The gateway's composition root: every service is created and wired here, nowhere else.</summary>
public static class GatewayServices
{
    public static GatewayOptions AddLorekeeperGateway(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(GatewayOptions.Section).Get<GatewayOptions>() ?? new GatewayOptions();
        services.AddSingleton(options);
        services.AddMemoryCache();
        services.AddSingleton(_ => PriceTableJson.Parse(File.ReadAllText(options.PricingFile ?? FileContent.Discover().PricingFile)));
        services.AddSingleton(_ => new NpcPromptAllowlist(WorldJson.Parse(File.ReadAllText(options.WorldFile ?? FileContent.Discover().WorldFile))));

        // Vendor SDK clients are the only registration tests replace; routing, metering and HTTP stay real.
        services.AddSingleton(_ => new VendorClients(ProviderClients.FromEnvironment()));
        services.AddSingleton<ILlmClient>(sp => CreateRoutedClient(options, sp.GetRequiredService<VendorClients>().ByProvider));
        services.AddSingleton<MeteredChatService>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                context.HttpContext.Response.ContentType = "application/json";
                await context.HttpContext.Response.WriteAsync(
                    GatewayProtocol.ErrorBody(GatewayProtocol.RateLimited, "Too many requests for this session."), cancellationToken);
            };
            limiter.AddPolicy(ChatEndpoint.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Request.Headers[GatewayProtocol.SessionHeader].ToString(),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.RequestsPerMinutePerSession,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        return options;
    }

    private static RoutingLlmClient CreateRoutedClient(GatewayOptions options, IReadOnlyDictionary<string, ILlmClient> providers)
    {
        var missing = options.Routes
            .Where(r => !providers.ContainsKey(ProviderNames.ForModel(r.Model)))
            .Select(r => $"'{r.Alias}' -> {r.Model} needs {KeyVariableFor(r.Model)}")
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException("Gateway routes without a provider key: " + string.Join("; ", missing));
        }

        return new RoutingLlmClient(providers, options.Routes, allowConcreteModels: false);
    }

    private static string KeyVariableFor(string model) =>
        ProviderNames.ForModel(model) == ProviderNames.Anthropic ? ProviderClients.AnthropicKeyVariable : ProviderClients.OpenAIKeyVariable;
}
