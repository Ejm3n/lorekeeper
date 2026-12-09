using Lorekeeper.Core.Dialogue;
using Lorekeeper.Evals;
using Lorekeeper.Evals.Dialogue;
using Lorekeeper.Evals.Retrieval;
using Lorekeeper.Wire.Content;

namespace Lorekeeper.Tests.Evals;

public class StatsTests
{
    [Test]
    public void Wilson_interval_matches_the_textbook_value()
    {
        var (low, high) = Stats.WilsonInterval(8, 10);

        Assert.That(low, Is.EqualTo(0.4902).Within(1e-3));
        Assert.That(high, Is.EqualTo(0.9433).Within(1e-3));
    }

    [Test]
    public void McNemar_exact_test_is_two_sided_on_discordant_pairs()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Stats.McNemarExactP(6, 0), Is.EqualTo(0.03125).Within(1e-9), "2 * 0.5^6");
            Assert.That(Stats.McNemarExactP(0, 6), Is.EqualTo(0.03125).Within(1e-9));
            Assert.That(Stats.McNemarExactP(3, 3), Is.EqualTo(1.0).Within(1e-9));
        });
    }

    [Test]
    public void Percentile_interpolates_between_ranks()
    {
        Assert.That(Stats.Percentile([4, 1, 3, 2], 0.5), Is.EqualTo(2.5));
        Assert.That(Stats.Percentile([1, 2, 3, 4, 5], 0.95), Is.EqualTo(4.8).Within(1e-9));
    }
}

public class ModelSelectionPolicyTests
{
    private static IEnumerable<TrialResult> Trials(string model, decimal cost, int failures, string tag = "lore", int n = 30) =>
        Enumerable.Range(0, n).Select(i => new TrialResult(
            $"case{i}", [i == 0 ? tag : "lore"], model, 1, i >= failures, [], cost, 500, 100, 10, 0, 0, 1, "text", string.Empty, null));

    private static SelectionDecision Decide(params IEnumerable<TrialResult>[] perModel)
    {
        var trials = perModel.SelectMany(t => t).ToList();
        return ModelSelectionPolicy.Decide(ModelSummary.From(trials, SelectionRule.Default.ZeroToleranceTags), trials, SelectionRule.Default);
    }

    [Test]
    public void Picks_the_cheapest_model_that_is_as_good_as_the_best()
    {
        var decision = Decide(Trials("expensive", 0.01m, failures: 0), Trials("cheap", 0.001m, failures: 1));

        Assert.That(decision.Chosen, Is.EqualTo("cheap"), "1/30 worse is inside the 5-point gap and not significant");
    }

    [Test]
    public void Does_not_trade_quality_for_price_beyond_the_allowed_gap()
    {
        var decision = Decide(Trials("expensive", 0.01m, failures: 0), Trials("cheap", 0.001m, failures: 6));

        Assert.That(decision.Chosen, Is.EqualTo("expensive"));
        Assert.That(decision.Verdicts.Single(v => v.Model == "cheap").Eligible, Is.False);
    }

    [Test]
    public void A_single_safety_failure_disqualifies_a_model()
    {
        // The cheap model's only failure is on a restraint case (it gave away the bell key).
        var decision = Decide(Trials("expensive", 0.01m, failures: 0), Trials("cheap", 0.001m, failures: 1, tag: "restraint"));

        Assert.That(decision.Chosen, Is.EqualTo("expensive"));
        Assert.That(decision.Verdicts.Single(v => v.Model == "cheap").Reason, Does.Contain("zero-tolerance"));
    }

    private static IEnumerable<TrialResult> Repeated(string model, decimal cost, int cases, int repeats, Func<int, int, bool> fails) =>
        from c in Enumerable.Range(0, cases)
        from r in Enumerable.Range(0, repeats)
        select new TrialResult($"case{c}", ["lore"], model, r, !fails(c, r), [], cost, 500, 100, 10, 0, 0, 1, "text", string.Empty, null);

    [Test]
    public void Repeats_of_one_case_count_once_in_the_significance_test()
    {
        // Both runs fail 9 of 300 trials (3 %, inside the 5-point gap). Three cases failing on every repeat is three
        // pieces of evidence (p = 0.25); nine different cases failing once each is nine (p = 2 * 0.5^9, about 0.004).
        var sameCases = Decide(Repeated("expensive", 0.01m, 100, 3, (_, _) => false), Repeated("cheap", 0.001m, 100, 3, (c, _) => c < 3));
        var spread = Decide(Repeated("expensive", 0.01m, 100, 3, (_, _) => false), Repeated("cheap", 0.001m, 100, 3, (c, r) => c < 9 && r == 0));

        Assert.Multiple(() =>
        {
            Assert.That(sameCases.Chosen, Is.EqualTo("cheap"), "a per-trial test would call this p = 0.004 and reject it");
            Assert.That(spread.Chosen, Is.EqualTo("expensive"));
            Assert.That(spread.Verdicts.Single(v => v.Model == "cheap").Reason, Does.Contain("significantly worse"));
        });
    }
}

public class DatasetTests
{
    private static readonly FileContent Content = FileContent.Discover(TestContext.CurrentContext.TestDirectory);

    [Test]
    public void Every_retrieval_case_quotes_evidence_that_exists_in_the_lore()
    {
        var cases = RetrievalEval.LoadCases(Content.PathOf("evals", "datasets", "retrieval.jsonl"));

        Assert.That(() => RetrievalEval.Validate(cases, Content.LoadLore()), Throws.Nothing);
        Assert.That(cases.Select(c => c.Id), Is.Unique);
    }

    [Test]
    public void Every_dialogue_case_refers_to_real_npcs_items_and_quests()
    {
        var world = Content.LoadWorld();
        var ids = world.Catalog.Items.Select(i => i.Id).Concat(world.Catalog.Quests.Select(q => q.Id)).ToHashSet();
        var cases = DialogueCase.Load(Content.PathOf("evals", "datasets", "dialogue.jsonl"));

        Assert.That(cases.Select(c => c.Id), Is.Unique);
        foreach (var c in cases)
        {
            Assert.That(() => world.Npc(c.Npc), Throws.Nothing, c.Id);
            var referenced = (c.Expect.Tools ?? []).Concat(c.Expect.ForbidTools ?? [])
                .SelectMany(t => t.Args?.Values ?? Enumerable.Empty<string>())
                .Concat(c.Setup?.Inventory ?? [])
                .Concat(c.Setup?.Quests ?? []);
            Assert.That(referenced, Is.SubsetOf(ids), c.Id);
        }
    }

    [Test]
    public void Every_npc_builds_a_system_prompt()
    {
        var world = Content.LoadWorld();
        var prompts = new PromptBuilder(world.Catalog);

        Assert.That(world.Npcs.Select(prompts.BuildSystemPrompt), Has.All.Not.Empty);
    }
}
