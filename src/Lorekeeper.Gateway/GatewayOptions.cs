using Lorekeeper.Providers;

namespace Lorekeeper.Gateway;

/// <summary>Bound from the "Gateway" section of appsettings.json; every limit the gateway enforces lives here.</summary>
public sealed class GatewayOptions
{
    public const string Section = "Gateway";

    /// <summary>The only models a client may use, by alias. Changing a model here ships without a game build.</summary>
    public List<ModelRoute> Routes { get; init; } = [];

    /// <summary>Spend cap per player session. Checked before each call, so the calls in flight when it is reached overshoot it.</summary>
    public decimal SessionBudgetUsd { get; init; } = 0.25m;

    /// <summary>Kill switch for the whole process: once reached, every call fails until restart or a higher cap.</summary>
    public decimal ProcessBudgetUsd { get; init; } = 20m;

    /// <summary>A session's ledger is dropped after this much inactivity.</summary>
    public int SessionIdleMinutes { get; init; } = 60;

    public int RequestsPerMinutePerSession { get; init; } = 30;

    /// <summary>Server-side cap on <c>max_output_tokens</c>: output is the most expensive token kind.</summary>
    public int MaxOutputTokens { get; init; } = 1024;

    public int MaxRequestBytes { get; init; } = 256 * 1024;

    /// <summary>Price table path; defaults to config/pricing.json in the repository.</summary>
    public string? PricingFile { get; init; }

    /// <summary>
    /// World definition path; defaults to content/world/world.json in the repository. The gateway serves only the
    /// NPC prompts built from it, so it must be the same file the game build ships.
    /// </summary>
    public string? WorldFile { get; init; }
}
