using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Wire.Json;

namespace Lorekeeper.Evals.Dialogue;

public sealed record TrialResult(
    string CaseId,
    IReadOnlyList<string> Tags,
    string Model,
    int Repeat,
    bool Passed,
    IReadOnlyList<Check> Checks,
    decimal CostUsd,
    double LatencyMs,
    long InputTokens,
    long OutputTokens,
    long CacheReadTokens,
    long CacheWriteTokens,
    int LlmCalls,
    string NpcText,
    string ToolCalls,
    string? Error);

/// <summary>
/// Runs every case against every model, <c>repeats</c> times (models are not deterministic, one sample per case
/// hides flakiness). Each trial gets a fresh world and history, so trials are independent and can run in parallel.
/// </summary>
public sealed class DialogueEvalRunner
{
    private readonly WorldDefinition _world;
    private readonly IRetriever _lore;
    private readonly ILlmClient _llm;
    private readonly PriceTable _prices;
    private readonly IReadOnlyList<ITurnScorer> _scorers;
    private readonly int _parallelism;

    public DialogueEvalRunner(WorldDefinition world, IRetriever lore, ILlmClient llm, PriceTable prices, IReadOnlyList<ITurnScorer> scorers, int parallelism)
    {
        _world = world;
        _lore = lore;
        _llm = llm;
        _prices = prices;
        _scorers = scorers;
        _parallelism = Math.Max(1, parallelism);
    }

    /// <summary>The agent settings every trial runs with; the cost estimate prices the same limits.</summary>
    public static NpcAgentOptions AgentOptions(string model) => new(model);

    public async Task<IReadOnlyList<TrialResult>> RunAsync(
        IReadOnlyList<DialogueCase> cases,
        IReadOnlyList<string> models,
        int repeats,
        CostLedger runLedger,
        decimal budgetUsd,
        CancellationToken cancellationToken)
    {
        // The budget is shared by all trials: a runaway run stops itself instead of draining the account.
        var budgeted = new MeteredLlmClient(_llm, _prices, runLedger, budgetUsd);
        var jobs = (from model in models from testCase in cases from repeat in Enumerable.Range(1, repeats) select (model, testCase, repeat)).ToList();
        var results = new TrialResult[jobs.Count];
        using var gate = new SemaphoreSlim(_parallelism);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var tasks = jobs.Select(async (job, index) =>
        {
            await gate.WaitAsync(stop.Token);
            try
            {
                results[index] = await RunTrialAsync(budgeted, job.model, job.testCase, job.repeat, stop.Token);
            }
            catch (BudgetExceededException)
            {
                await stop.CancelAsync();
            }
            finally
            {
                gate.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Budget stop: return what finished, the report marks the run as partial.
        }

        return results.Where(r => r != null).ToList();
    }

    private async Task<TrialResult> RunTrialAsync(ILlmClient budgeted, string model, DialogueCase testCase, int repeat, CancellationToken cancellationToken)
    {
        // A trial ledger prices this trial alone, call by call (long-context tiers depend on each call's prompt size).
        var trialLedger = new CostLedger();
        var llm = new MeteredLlmClient(budgeted, _prices, trialLedger);
        var world = new InMemoryGameWorld(_world.Catalog, testCase.Setup?.Inventory, testCase.Setup?.Quests);
        var persona = _world.Npc(testCase.Npc);
        var agent = new NpcAgent(
            persona,
            llm,
            _lore,
            NpcToolset.Create(world, persona.NpcId),
            new PromptBuilder(_world.Catalog),
            new ConversationHistory(HeuristicTokenEstimator.Instance, maxTokens: 6000),
            AgentOptions(model));

        try
        {
            var turn = await agent.RespondAsync(testCase.Say, cancellationToken);
            var checks = new List<Check>();
            foreach (var scorer in _scorers)
            {
                checks.AddRange(await scorer.ScoreAsync(testCase, turn, cancellationToken));
            }

            var usage = trialLedger.TotalUsage;
            return new TrialResult(
                testCase.Id, testCase.TagList, model, repeat, checks.All(c => c.Passed), checks,
                trialLedger.TotalUsd, turn.Latency.TotalMilliseconds,
                usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens,
                turn.LlmCalls, turn.NpcText, ToolScorer.Summarize(turn), null);
        }
        catch (LlmException ex) when (ex is not BudgetExceededException)
        {
            var usage = trialLedger.TotalUsage;
            return new TrialResult(
                testCase.Id, testCase.TagList, model, repeat, false, [new Check("model call", false, ex.Message)],
                trialLedger.TotalUsd, 0, usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens,
                trialLedger.Calls, string.Empty, string.Empty, ex.Message);
        }
    }
}
