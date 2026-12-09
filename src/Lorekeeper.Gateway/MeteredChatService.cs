using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Llm;
using Microsoft.Extensions.Caching.Memory;

namespace Lorekeeper.Gateway;

/// <summary>A request the gateway refuses before spending anything (maps to 400).</summary>
public sealed class GatewayRequestException : Exception
{
    public GatewayRequestException()
    {
    }

    public GatewayRequestException(string message)
        : base(message)
    {
    }

    public GatewayRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The gateway's spend policy around the routed model client: only configured aliases, only the game's NPC prompts
/// (<see cref="NpcPromptAllowlist"/>), a server-side output cap, a budget per session and a process-wide kill switch. Both budgets reuse <see cref="MeteredLlmClient"/>,
/// the same meter the evals use, so the gateway and the eval reports price calls identically.
/// </summary>
public sealed partial class MeteredChatService
{
    private readonly ILlmClient _processClient;
    private readonly PriceTable _prices;
    private readonly IMemoryCache _sessions;
    private readonly GatewayOptions _options;
    private readonly HashSet<string> _aliases;
    private readonly NpcPromptAllowlist _prompts;
    private readonly ILogger<MeteredChatService> _log;
    private readonly object _sessionGate = new();

    public MeteredChatService(
        ILlmClient routed,
        PriceTable prices,
        NpcPromptAllowlist prompts,
        IMemoryCache sessions,
        GatewayOptions options,
        ILogger<MeteredChatService> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(prompts);
        if (options.Routes.Count == 0)
        {
            throw new InvalidOperationException("Gateway:Routes is empty; configure at least one model alias.");
        }

        foreach (var route in options.Routes)
        {
            // Fail at startup, not on the first player: a model without a price cannot be budgeted.
            _ = prices.Get(route.Model);
        }

        _prices = prices;
        _prompts = prompts;
        _sessions = sessions;
        _options = options;
        _log = log;
        _aliases = options.Routes.Select(r => r.Alias).ToHashSet(StringComparer.Ordinal);
        ProcessLedger = new CostLedger();
        _processClient = new MeteredLlmClient(routed, prices, ProcessLedger, options.ProcessBudgetUsd);
    }

    public CostLedger ProcessLedger { get; }

    public async Task<ChatResponse> CompleteAsync(string sessionId, ChatRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_aliases.Contains(request.Model))
        {
            throw new GatewayRequestException($"Unknown model alias '{request.Model}'. Known: {string.Join(", ", _aliases)}.");
        }

        if (request.MaxOutputTokens > _options.MaxOutputTokens)
        {
            throw new GatewayRequestException($"max_output_tokens {request.MaxOutputTokens} is above the gateway cap of {_options.MaxOutputTokens}.");
        }

        if (_prompts.Refusal(request) is { } refusal)
        {
            throw new GatewayRequestException(refusal);
        }

        var ledger = SessionLedger(sessionId);
        var client = new MeteredLlmClient(_processClient, _prices, ledger, _options.SessionBudgetUsd);
        var response = await client.CompleteAsync(request, cancellationToken);

        LogCall(_log, sessionId, request.Model, response.Model, response.Usage.PromptTokens, response.Usage.CacheReadTokens, response.Usage.OutputTokens, ledger.TotalUsd, ProcessLedger.TotalUsd);
        return response;
    }

    public CostLedger SessionLedger(string sessionId)
    {
        // IMemoryCache.GetOrCreate is not atomic; the lock keeps two first calls of a session on one ledger.
        lock (_sessionGate)
        {
            return _sessions.GetOrCreate("session:" + sessionId, entry =>
            {
                entry.SlidingExpiration = TimeSpan.FromMinutes(_options.SessionIdleMinutes);
                return new CostLedger();
            })!;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "session={SessionId} alias={Alias} model={Model} prompt={PromptTokens} cached={CachedTokens} output={OutputTokens} session_usd={SessionUsd} process_usd={ProcessUsd}")]
    private static partial void LogCall(ILogger logger, string sessionId, string alias, string model, long promptTokens, long cachedTokens, long outputTokens, decimal sessionUsd, decimal processUsd);
}
