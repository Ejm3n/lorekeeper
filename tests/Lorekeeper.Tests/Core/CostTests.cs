using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Resilience;

namespace Lorekeeper.Tests.Core;

public class PriceTableTests
{
    private static readonly PriceTable Prices = new(
        [new ModelPrice("claude-haiku-5-5", new PriceTier(0.10m, 0.50m, 0.01m, 0.125m))],
        "2026-12-08",
        "test");

    [Test]
    public void Resolves_dated_snapshots_to_their_base_model()
    {
        Assert.That(Prices.Get("claude-haiku-5-5-20261001").ModelId, Is.EqualTo("claude-haiku-5-5"));
    }

    [Test]
    public void Does_not_match_a_different_model_that_shares_a_prefix()
    {
        Assert.That(Prices.TryGet("claude-haiku-5-50", out _), Is.False);
    }

    [Test]
    public void Unpriced_models_are_an_error_not_a_free_call()
    {
        Assert.That(() => Prices.Get("gpt-unknown"), Throws.TypeOf<KeyNotFoundException>());
    }
}

public class CostCalculatorTests
{
    private static readonly ModelPrice Price = new(
        "m",
        new PriceTier(2m, 10m, 0.10m, 2.50m),
        longContextThresholdTokens: 1000,
        longContext: new PriceTier(4m, 15m, 0.20m, 4m));

    [Test]
    public void Prices_every_token_kind_at_its_own_rate()
    {
        var usage = new TokenUsage(inputTokens: 300, outputTokens: 100, cacheReadTokens: 400, cacheWriteTokens: 200);

        // 300*2 + 100*10 + 400*0.10 + 200*2.50 = 600 + 1000 + 40 + 500 = 2140 per million.
        Assert.That(CostCalculator.Calculate(usage, Price), Is.EqualTo(0.002140m));
    }

    [Test]
    public void Long_context_tier_is_chosen_by_the_whole_prompt_including_cache()
    {
        // 300 uncached + 800 cached = 1100 prompt tokens: above the 1000 threshold.
        var usage = new TokenUsage(inputTokens: 300, outputTokens: 100, cacheReadTokens: 800);

        // 300*4 + 100*15 + 800*0.20 = 1200 + 1500 + 160 = 2860 per million.
        Assert.That(CostCalculator.Calculate(usage, Price), Is.EqualTo(0.002860m));
    }
}

public class MeteredLlmClientTests
{
    private static readonly PriceTable Prices = new([new ModelPrice("test-model", new PriceTier(2m, 0m, 0m, 0m))], "today", "test");

    [Test]
    public async Task Records_each_call_and_stops_before_the_call_that_would_start_over_budget()
    {
        var oneDollarCall = Responses.Text("ok", new TokenUsage(500_000, 0)); // 0.5M input tokens at $2/M
        var inner = new ScriptedLlmClient(oneDollarCall);
        var ledger = new CostLedger();
        var metered = new MeteredLlmClient(inner, Prices, ledger, budgetUsd: 1.5m);
        var request = new ChatRequest("test-model", "system", [ChatMessage.User("hi")], [], 100);

        await metered.CompleteAsync(request);
        await metered.CompleteAsync(request); // starts at $1.00 < $1.50, may overshoot to $2.00

        Assert.Multiple(() =>
        {
            Assert.That(() => metered.CompleteAsync(request), Throws.TypeOf<BudgetExceededException>());
            Assert.That(inner.Requests, Has.Count.EqualTo(2), "the third call must not reach the provider");
            Assert.That(ledger.TotalUsd, Is.EqualTo(2.0m));
            Assert.That(ledger.Calls, Is.EqualTo(2));
        });
    }
}

public class RetryTests
{
    private static readonly RetryPolicy Policy = new(3, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(8));

    [Test]
    public void Delay_is_full_jitter_under_an_exponential_ceiling()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Policy.ComputeDelay(1, 0.5), Is.EqualTo(TimeSpan.FromMilliseconds(250)));
            Assert.That(Policy.ComputeDelay(3, 1.0), Is.EqualTo(TimeSpan.FromMilliseconds(2000)));
            Assert.That(Policy.ComputeDelay(40, 1.0), Is.EqualTo(TimeSpan.FromSeconds(8)), "capped, and no overflow");
        });
    }

    [Test]
    public void Never_waits_less_than_the_server_asked()
    {
        Assert.That(Policy.ComputeDelay(1, 0.1, serverHint: TimeSpan.FromSeconds(3)), Is.EqualTo(TimeSpan.FromSeconds(3)));
    }

    [Test]
    public async Task Retries_transient_failures_then_succeeds()
    {
        var waits = new List<TimeSpan>();
        var inner = new ScriptedLlmClient((_, call) => call < 2
            ? Task.FromException<ChatResponse>(new LlmException("overloaded", isTransient: true))
            : Task.FromResult(Responses.Text("ok")));
        var client = new RetryingLlmClient(inner, Policy, (wait, _) => { waits.Add(wait); return Task.CompletedTask; }, () => 0.5);

        var response = await client.CompleteAsync(new ChatRequest("m", "s", [ChatMessage.User("hi")], [], 10));

        Assert.Multiple(() =>
        {
            Assert.That(response.Text, Is.EqualTo("ok"));
            Assert.That(waits, Is.EqualTo(new[] { TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500) }));
        });
    }

    [Test]
    public void Does_not_retry_permanent_failures()
    {
        var inner = new ScriptedLlmClient((_, _) => Task.FromException<ChatResponse>(new LlmException("bad request", isTransient: false)));
        var client = new RetryingLlmClient(inner, Policy, (_, _) => Task.CompletedTask);

        Assert.That(() => client.CompleteAsync(new ChatRequest("m", "s", [ChatMessage.User("hi")], [], 10)), Throws.TypeOf<LlmException>());
        Assert.That(inner.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void Gives_up_after_max_attempts()
    {
        var inner = new ScriptedLlmClient((_, _) => Task.FromException<ChatResponse>(new LlmException("overloaded", isTransient: true)));
        var client = new RetryingLlmClient(inner, Policy, (_, _) => Task.CompletedTask);

        Assert.That(() => client.CompleteAsync(new ChatRequest("m", "s", [ChatMessage.User("hi")], [], 10)), Throws.TypeOf<LlmException>());
        Assert.That(inner.Requests, Has.Count.EqualTo(3));
    }
}
