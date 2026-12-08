using System.Globalization;
using System.Text.Json;
using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Evals;
using Lorekeeper.Evals.Cost;
using Lorekeeper.Evals.Dialogue;
using Lorekeeper.Evals.Retrieval;
using Lorekeeper.Providers;
using Lorekeeper.Wire.Content;
using Lorekeeper.Wire.Json;
using Newtonsoft.Json;

// Lorekeeper evals. Every command writes a Markdown report; `retrieval` and `cost` are offline and free.
//   retrieval [--min-recall3 0.80]
//   dialogue  --models claude-haiku-5-5,gpt-6-luna [--repeats 3] [--max-usd 1.00] [--judge claude-sonnet-5-5] [--tags tools,restraint] [--offline]
//   cost      [--turns 12]
// Reports must read the same on every machine, whatever its locale.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var options = Args.Parse(args.Skip(1));
var content = FileContent.Discover();
var command = args.FirstOrDefault() ?? "help";

return command switch
{
    "retrieval" => Retrieval(),
    "dialogue" => await DialogueAsync(),
    "cost" => Cost(),
    _ => Help(),
};

int Retrieval()
{
    var lore = content.LoadLore();
    var cases = RetrievalEval.LoadCases(content.PathOf("evals", "datasets", "retrieval.jsonl"));
    var scores = RetrievalEval.Run(lore, cases);
    var recommended = RetrievalEval.Recommend(scores, cases.Count);
    var chunker = LoreIndex.CreateChunker();
    var retriever = LoreIndex.CreateRetriever(LoreIndex.Chunk(lore, chunker)).Name;
    var production = scores.Single(s => s.Config.Chunker == chunker.Name && s.Config.Retriever == retriever);
    var report = RetrievalEval.ToMarkdown(scores, recommended, production, cases.Count, "content/lore");
    var path = content.PathOf("evals", "results", "retrieval.md");
    File.WriteAllText(path, report);
    Console.WriteLine(report);
    Console.WriteLine($"Wrote {path}");

    // CI gate: the production config must not regress below the agreed recall.
    var gate = options.Double("min-recall3", 0);
    if (production.RecallAt3 < gate)
    {
        Console.Error.WriteLine($"FAIL: production retrieval R@3 {production.RecallAt3:P0} < gate {gate:P0}");
        return 1;
    }

    return 0;
}

async Task<int> DialogueAsync()
{
    var offline = options.Flag("offline");
    var models = offline ? [OfflineLlmClient.ModelId] : options.List("models");
    if (models.Count == 0)
    {
        Console.Error.WriteLine("Pass --models a,b or --offline.");
        return 2;
    }

    var world = content.LoadWorld();
    var lore = LoreIndex.Build(content.LoadLore());
    var prices = content.LoadPrices();
    var providers = ProviderClients.FromEnvironment();
    ILlmClient llm;
    if (offline)
    {
        llm = new OfflineLlmClient();
        prices = new PriceTable(prices.Models.Append(new ModelPrice(OfflineLlmClient.ModelId, new PriceTier(0, 0, 0, 0))), prices.AsOf, prices.Source);
    }
    else
    {
        llm = new RoutingLlmClient(providers, [], allowConcreteModels: true);
        foreach (var model in models)
        {
            _ = prices.Get(model); // fail before spending anything if a model has no price
        }
    }

    var cases = DialogueCase.Load(content.PathOf("evals", "datasets", "dialogue.jsonl"));
    var tags = options.List("tags");
    if (tags.Count > 0)
    {
        cases = cases.Where(c => c.TagList.Any(tags.Contains)).ToList();
    }

    var scorers = new List<ITurnScorer> { new OutcomeScorer(), new ToolScorer(), new TextScorer() };
    CostLedger? judgeLedger = null;
    var judgeModel = options.String("judge");
    if (judgeModel != null && !offline)
    {
        judgeLedger = new CostLedger();
        var judgeClient = new MeteredLlmClient(new RoutingLlmClient(providers, [], allowConcreteModels: true), prices, judgeLedger, options.Decimal("judge-max-usd", 1.00m));
        scorers.Add(new LlmJudgeScorer(judgeClient, judgeModel));
    }

    var repeats = options.Int("repeats", offline ? 1 : 3);
    var budget = options.Decimal("max-usd", 1.00m);
    var expected = models.Count * cases.Count * repeats;
    Console.WriteLine($"Running {expected} trials ({models.Count} models x {cases.Count} cases x {repeats}), budget ${budget}.");

    var runLedger = new CostLedger();
    var runner = new DialogueEvalRunner(world, lore, llm, prices, scorers, options.Int("parallel", 4));
    var trials = await runner.RunAsync(cases, models, repeats, runLedger, budget, CancellationToken.None);

    var rule = SelectionRule.Default;
    var summaries = ModelSummary.From(trials, rule.ZeroToleranceTags);
    var decision = ModelSelectionPolicy.Decide(summaries, trials, rule);
    var runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + (offline ? "-offline" : string.Empty);
    var report = DialogueReport.ToMarkdown(runId, trials, summaries, decision, prices, runLedger, judgeLedger, expected, offline);

    var runDir = content.PathOf("evals", ".runs", runId);
    Directory.CreateDirectory(runDir);
    File.WriteAllText(Path.Combine(runDir, "report.md"), report);
    File.WriteAllLines(Path.Combine(runDir, "trials.jsonl"), trials.Select(t => System.Text.Json.JsonSerializer.Serialize(t, JsonOptions.Web)));
    Console.WriteLine(report);
    Console.WriteLine($"Wrote {runDir}. Copy report.md to evals/results/ when it backs a decision.");
    return 0;
}

int Cost()
{
    var world = content.LoadWorld();
    var prices = content.LoadPrices();
    var persona = world.Npc("maren");
    var tokens = HeuristicTokenEstimator.Instance;
    var systemTokens = tokens.Estimate(new PromptBuilder(world.Catalog).BuildSystemPrompt(persona));
    var tools = NpcToolset.Create(new InMemoryGameWorld(world.Catalog), persona.NpcId).Specs;
    var toolsJson = ChatJsonCodec.EncodeRequest(new ChatRequest("x", string.Empty, [ChatMessage.User("x")], tools, 1))["tools"]!.ToString(Formatting.None);
    var toolTokens = tokens.Estimate(toolsJson);

    var lore = LoreIndex.Chunk(content.LoadLore(), LoreIndex.CreateChunker());
    var assumptions = new ProjectionAssumptions(Turns: options.Int("turns", 12), LoreTokensPerTurn: (int)(lore.Average(c => c.TokenEstimate) * 3));
    var rows = prices.Models.Select(p => CostProjection.Simulate(p, systemTokens + toolTokens, assumptions)).ToList();
    var report = CostProjection.ToMarkdown(rows, assumptions, prices, systemTokens, toolTokens);
    var path = content.PathOf("evals", "results", "cost-projection.md");
    File.WriteAllText(path, report);
    Console.WriteLine(report);
    Console.WriteLine($"Wrote {path}");
    return 0;
}

static int Help()
{
    Console.WriteLine("usage: evals retrieval | dialogue --models a,b [--offline] | cost");
    return 2;
}

/// <summary>Tiny --key value parser; enough for three commands, no dependency needed.</summary>
internal sealed class Args
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public static Args Parse(IEnumerable<string> args)
    {
        var parsed = new Args();
        string? key = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                key = arg[2..];
                parsed._values[key] = "true";
            }
            else if (key != null)
            {
                parsed._values[key] = arg;
                key = null;
            }
        }

        return parsed;
    }

    public bool Flag(string name) => _values.ContainsKey(name);

    public string? String(string name) => _values.GetValueOrDefault(name);

    public int Int(string name, int fallback) => _values.TryGetValue(name, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public double Double(string name, double fallback) => _values.TryGetValue(name, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public decimal Decimal(string name, decimal fallback) => _values.TryGetValue(name, out var v) ? decimal.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public IReadOnlyList<string> List(string name) =>
        _values.TryGetValue(name, out var v) ? v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
}
