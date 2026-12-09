using Lorekeeper.Core.Rag;
using Lorekeeper.Evals.Cost;
using Lorekeeper.Evals.Dialogue;
using Lorekeeper.Wire.Content;

namespace Lorekeeper.Tests.Evals;

public class DialogueCostEstimatorTests
{
    private static readonly FileContent Content = FileContent.Discover(TestContext.CurrentContext.TestDirectory);

    private static DialogueCostEstimator Estimator() => new(
        LoreIndex.Build(Content.LoadLore()),
        Content.LoadPrices(),
        new PromptFootprint(Content.LoadWorld(), HeuristicTokenEstimator.Instance),
        new ProjectionAssumptions());

    private static IReadOnlyList<DialogueCase> Cases() => DialogueCase.Load(Content.PathOf("evals", "datasets", "dialogue.jsonl"));

    [Test]
    public void Cases_that_expect_tools_cost_a_second_call()
    {
        var cases = Cases();
        var toolCases = cases.Count(c => c.Expect.Tools is { Count: > 0 });

        var row = Estimator().Estimate(cases, ["claude-haiku-5-5"], repeats: 2, judgeModel: null).Models.Single();

        Assert.That(toolCases, Is.GreaterThan(0), "the dataset must exercise tool calls");
        Assert.That(row.Trials, Is.EqualTo(cases.Count * 2));
        Assert.That(row.Calls, Is.EqualTo((cases.Count + toolCases) * 2));
    }

    [Test]
    public void The_ceiling_is_above_the_expected_spend_for_every_priced_model_and_the_judge()
    {
        var models = Content.LoadPrices().Models.Select(m => m.ModelId).ToList();

        var estimate = Estimator().Estimate(Cases(), models, repeats: 1, judgeModel: "claude-opus-5-5");
        var judge = estimate.Judge ?? throw new AssertionException("a judge model was given, so the estimate has a judge row");

        Assert.Multiple(() =>
        {
            foreach (var row in estimate.Models.Append(judge))
            {
                Assert.That(row.ExpectedUsd, Is.GreaterThan(0m), row.Model);
                Assert.That(row.CeilingUsd, Is.GreaterThan(row.ExpectedUsd), row.Model);
            }
        });
    }

    [Test]
    public void Anthropic_reads_the_stable_prefix_after_the_first_trial_of_an_npc()
    {
        var oneCase = Cases().Where(c => c.Expect.Tools is null or { Count: 0 }).Take(1).ToList();

        var once = Estimator().Estimate(oneCase, ["claude-haiku-5-5"], repeats: 1, judgeModel: null).Models.Single();
        var twice = Estimator().Estimate(oneCase, ["claude-haiku-5-5"], repeats: 2, judgeModel: null).Models.Single();

        Assert.That(once.CacheReadTokens, Is.Zero, "the first trial writes the prefix");
        Assert.That(twice.CacheReadTokens, Is.GreaterThan(0), "the second trial reads it");
    }

    [Test]
    public void An_unpriced_model_fails_before_anything_is_estimated()
    {
        Assert.That(
            () => Estimator().Estimate(Cases(), ["no-such-model"], repeats: 1, judgeModel: null),
            Throws.TypeOf<KeyNotFoundException>());
    }

    [Test]
    public void The_judge_prompt_is_the_same_text_on_every_os()
    {
        // The estimate in evals/results is generated on Windows and checked on Linux by CI, and the same text goes
        // to the judge model. A platform newline would make both depend on where the code ran.
        var lore = LoreIndex.Build(Content.LoadLore());
        var testCase = Cases()[0];

        var prompt = LlmJudgeScorer.BuildPrompt(testCase, lore.Search(testCase.Say, 4), "The ferry leaves at dawn.");

        Assert.That(prompt, Does.Not.Contain("\r"));
        Assert.That(prompt, Does.StartWith("LORE:\n").And.EndWith($"\nPLAYER: {testCase.Say}\nNPC: The ferry leaves at dawn.\n"));
    }
}
