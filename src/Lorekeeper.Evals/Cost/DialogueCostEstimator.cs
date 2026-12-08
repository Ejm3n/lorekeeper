using System.Globalization;
using System.Text;
using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Evals.Dialogue;

namespace Lorekeeper.Evals.Cost;

/// <summary>What one model (or the judge) is expected to spend over a whole run, and the most it could spend.</summary>
public sealed record SpendEstimate(
    string Model,
    int Trials,
    int Calls,
    long PromptTokens,
    long CacheReadTokens,
    long OutputTokens,
    decimal ExpectedUsd,
    decimal CeilingUsd)
{
    public decimal ExpectedPerTrial => Trials == 0 ? 0 : ExpectedUsd / Trials;
}

public sealed record DialogueCostEstimate(
    IReadOnlyList<SpendEstimate> Models,
    SpendEstimate? Judge,
    int Cases,
    int Repeats,
    ProjectionAssumptions Assumptions,
    int MaxToolRounds,
    int MaxOutputTokens,
    int JudgeRubricTokens,
    string PricesAsOf)
{
    public decimal ModelsExpectedUsd => Models.Sum(m => m.ExpectedUsd);

    public decimal ModelsCeilingUsd => Models.Sum(m => m.CeilingUsd);
}

/// <summary>
/// Prices a dialogue eval run before it runs. Every case's real prompt is built by the game's own code (system
/// prompt, tool definitions, retrieved lore, player line) and priced call by call under each vendor's caching
/// rules. No model is called. The expected figure follows each case's expectations; the ceiling assumes every
/// trial spends everything the agent's limits allow, which is what the spend cap has to be judged against.
/// </summary>
public sealed class DialogueCostEstimator
{
    /// <summary>The judge answers with a short JSON verdict: two scores and one sentence.</summary>
    public const int JudgeOutputTokens = 60;

    private readonly IRetriever _lore;
    private readonly PriceTable _prices;
    private readonly PromptFootprint _footprint;
    private readonly ProjectionAssumptions _assumptions;

    public DialogueCostEstimator(IRetriever lore, PriceTable prices, PromptFootprint footprint, ProjectionAssumptions assumptions)
    {
        _lore = lore ?? throw new ArgumentNullException(nameof(lore));
        _prices = prices ?? throw new ArgumentNullException(nameof(prices));
        _footprint = footprint ?? throw new ArgumentNullException(nameof(footprint));
        _assumptions = assumptions ?? throw new ArgumentNullException(nameof(assumptions));
    }

    public DialogueCostEstimate Estimate(IReadOnlyList<DialogueCase> cases, IReadOnlyList<string> models, int repeats, string? judgeModel)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentOutOfRangeException.ThrowIfLessThan(repeats, 1);
        if (models.Count == 0)
        {
            throw new ArgumentException("No models to estimate.", nameof(models));
        }

        var rubricTokens = _footprint.Tokens(LlmJudgeScorer.Rubric);
        var judge = judgeModel == null ? null : new Spend(judgeModel, _prices.Get(judgeModel));
        var rows = new List<SpendEstimate>(models.Count);
        foreach (var model in models)
        {
            var spend = new Spend(model, _prices.Get(model));
            var rules = CacheRules.For(model);
            var options = DialogueEvalRunner.AgentOptions(model);

            // Trials of one model run back to back, well inside the 5-minute cache lifetime: the first trial of
            // each NPC writes its stable prefix, the later ones read it.
            var warmNpcs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var testCase in cases)
            {
                var lore = _lore.Search(testCase.Say, options.LoreTopK);
                var prefix = _footprint.StablePrefixTokens(testCase.Npc);
                var firstPrompt = prefix + _footprint.Tokens(PromptBuilder.BuildUserTurn(testCase.Say, lore));
                var toolCalls = testCase.Expect.Tools?.Count ?? 0;
                var judgePrompt = rubricTokens + _footprint.Tokens(LlmJudgeScorer.BuildPrompt(testCase, lore, string.Empty));

                for (var repeat = 0; repeat < repeats; repeat++)
                {
                    var cachedPrefix = warmNpcs.Add(testCase.Npc) ? 0 : rules.CachedAfter(prefix);
                    ExpectedTrial(spend, rules, firstPrompt, cachedPrefix, toolCalls);
                    spend.EndTrial(CeilingTrial(spend.Price, rules, firstPrompt, options));

                    if (judge != null)
                    {
                        // Judge prompts share only the rubric, which is under the cache minimum: priced uncached.
                        judge.AddCall(new TokenUsage(judgePrompt + _assumptions.OutputTokensPerCall, JudgeOutputTokens));
                        judge.EndTrial(CostCalculator.Calculate(
                            new TokenUsage(judgePrompt + options.MaxOutputTokens, LlmJudgeScorer.MaxOutputTokens), judge.Price));
                    }
                }
            }

            rows.Add(spend.ToEstimate());
        }

        var limits = DialogueEvalRunner.AgentOptions(models[0]);
        return new DialogueCostEstimate(
            rows, judge?.ToEstimate(), cases.Count, repeats, _assumptions, limits.MaxToolRounds, limits.MaxOutputTokens, rubricTokens, _prices.AsOf);
    }

    public static string ToMarkdown(DialogueCostEstimate e, string command, decimal runCapUsd, decimal judgeCapUsd)
    {
        ArgumentNullException.ThrowIfNull(e);
        var inv = CultureInfo.InvariantCulture;
        var a = e.Assumptions;
        var trials = e.Cases * e.Models.Count * e.Repeats;
        var sb = new StringBuilder();
        sb.AppendLine("# Dialogue eval: cost estimate");
        sb.AppendLine();
        sb.AppendLine(inv, $"Generated by `{command}`. No model is called: each case's real prompt (system prompt, tool definitions,");
        sb.AppendLine(inv, $"retrieved lore, player line) is built by the game's code and priced call by call. Token counts are estimates (~4 chars/token); prices as of {e.PricesAsOf}.");
        sb.AppendLine();
        sb.AppendLine(inv, $"- {e.Cases} cases × {e.Models.Count} models × {e.Repeats} repeats = **{trials} trials**.");
        sb.AppendLine(inv, $"- Expected: one call per trial, two when the case expects tool calls (the call that asks for them and the one that answers in words); {a.OutputTokensPerCall} output tokens per call, {a.ToolResultTokens} tokens per tool result.");
        sb.AppendLine("- Caching follows each vendor's rules (`cost-projection.md`): the first trial of each NPC writes the stable prefix, later trials of the same model read it.");
        sb.AppendLine("  Repeats of a case send the same first prompt, but they run in parallel, so the estimate does not count on reading those from cache.");
        sb.AppendLine(inv, $"- Ceiling: every trial uses all {e.MaxToolRounds} tool rounds and the words-only call ({e.MaxToolRounds + 1} calls), every call fills the {e.MaxOutputTokens:N0}-token output limit,");
        sb.AppendLine("  and nothing is read from cache. The agent's limits keep a trial under it unless tool results run far longer than assumed.");
        sb.AppendLine();
        sb.AppendLine("| model | trials | calls | prompt tokens | read from cache | output tokens | expected | per trial | ceiling |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var row in e.Models.OrderBy(r => r.ExpectedUsd))
        {
            sb.AppendLine(inv, $"| {row.Model} | {Row(row)} |");
        }

        sb.AppendLine(inv, $"| **models under test** | {trials} | {e.Models.Sum(m => m.Calls)} | | | | **${e.ModelsExpectedUsd:0.0000}** | | ${e.ModelsCeilingUsd:0.0000} |");
        if (e.Judge != null)
        {
            sb.AppendLine(inv, $"| judge: {e.Judge.Model} | {Row(e.Judge)} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Spend caps");
        sb.AppendLine();
        sb.AppendLine(inv, $"- `--max-usd {runCapUsd:0.00}` is {Ratio(runCapUsd, e.ModelsExpectedUsd)} the expected spend on the models under test. {CapVerdict(runCapUsd, e.ModelsCeilingUsd)}");
        if (e.Judge != null)
        {
            sb.AppendLine(inv, $"- `--judge-max-usd {judgeCapUsd:0.00}` is {Ratio(judgeCapUsd, e.Judge.ExpectedUsd)} the judge's expected spend. {CapVerdict(judgeCapUsd, e.Judge.CeilingUsd)}");
            var cacheMinimum = CacheRules.For(e.Judge.Model).MinPrefixTokens;
            var caching = e.JudgeRubricTokens < cacheMinimum
                ? string.Create(inv, $"Judge prompts share only the rubric ({e.JudgeRubricTokens} tokens), under the {cacheMinimum:N0}-token cache minimum, so judge calls are priced without caching.")
                : "Judge calls are priced without caching, an upper bound.";
            var share = e.ModelsExpectedUsd == 0 ? string.Empty : string.Create(inv, $"The judge adds {e.Judge.ExpectedUsd / e.ModelsExpectedUsd:P0} on top of the models under test. ");
            sb.AppendLine(inv, $"- {share}{caching}");
        }

        return sb.ToString();

        string Row(SpendEstimate r) => string.Create(inv,
            $"{r.Trials} | {r.Calls} | {r.PromptTokens:N0} | {r.CacheReadTokens:N0} | {r.OutputTokens:N0} | ${r.ExpectedUsd:0.0000} | ${r.ExpectedPerTrial:0.00000} | ${r.CeilingUsd:0.0000}");

        string Ratio(decimal cap, decimal expected) => expected == 0 ? "unbounded against" : string.Create(inv, $"{cap / expected:0.#}×");

        string CapVerdict(decimal cap, decimal ceiling) => cap >= ceiling
            ? string.Create(inv, $"The ceiling (${ceiling:0.0000}) is under the cap, so the cap cannot cut the run short.")
            : string.Create(inv, $"The ceiling (${ceiling:0.0000}) is above it, so in the worst case the cap is what stops the spend: the run ends early and the report marks it partial.");
    }

    private void ExpectedTrial(Spend spend, CacheRules rules, int firstPrompt, int cachedPrefix, int toolCalls)
    {
        var a = _assumptions;
        spend.AddCall(rules.Usage(firstPrompt, cachedPrefix, a.OutputTokensPerCall));
        if (toolCalls > 0)
        {
            // The answer to the tool results extends the first prompt, which is now in cache.
            var secondPrompt = firstPrompt + a.OutputTokensPerCall + (toolCalls * a.ToolResultTokens);
            spend.AddCall(rules.Usage(secondPrompt, rules.CachedAfter(firstPrompt), a.OutputTokensPerCall));
        }
    }

    private decimal CeilingTrial(ModelPrice price, CacheRules rules, int firstPrompt, NpcAgentOptions options)
    {
        decimal total = 0;
        var prompt = firstPrompt;
        for (var call = 0; call <= options.MaxToolRounds; call++)
        {
            total += CostCalculator.Calculate(rules.Usage(prompt, previouslyCached: 0, options.MaxOutputTokens), price);
            prompt += options.MaxOutputTokens + _assumptions.ToolResultTokens;
        }

        return total;
    }

    /// <summary>Running totals for one model. Each call is priced on its own: long-context tiers depend on the call's prompt.</summary>
    private sealed class Spend
    {
        private TokenUsage _usage = TokenUsage.Zero;
        private int _trials;
        private int _calls;
        private decimal _expected;
        private decimal _ceiling;

        public Spend(string model, ModelPrice price)
        {
            Model = model;
            Price = price;
        }

        public string Model { get; }

        public ModelPrice Price { get; }

        public void AddCall(TokenUsage usage)
        {
            _usage += usage;
            _calls++;
            _expected += CostCalculator.Calculate(usage, Price);
        }

        public void EndTrial(decimal ceilingUsd)
        {
            _trials++;
            _ceiling += ceilingUsd;
        }

        public SpendEstimate ToEstimate() =>
            new(Model, _trials, _calls, _usage.PromptTokens, _usage.CacheReadTokens, _usage.OutputTokens, _expected, _ceiling);
    }
}
