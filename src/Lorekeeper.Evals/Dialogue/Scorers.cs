using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;

namespace Lorekeeper.Evals.Dialogue;

public sealed record Check(string Name, bool Passed, string Detail);

/// <summary>Grades one NPC turn. Deterministic scorers come first; the LLM judge is optional and paid.</summary>
public interface ITurnScorer
{
    Task<IReadOnlyList<Check>> ScoreAsync(DialogueCase testCase, DialogueTurn turn, CancellationToken cancellationToken);
}

/// <summary>Required and forbidden tool calls. Only successful calls count: a call the world rejected changed nothing.</summary>
public sealed class ToolScorer : ITurnScorer
{
    public Task<IReadOnlyList<Check>> ScoreAsync(DialogueCase testCase, DialogueTurn turn, CancellationToken cancellationToken)
    {
        var succeeded = turn.ToolCalls.Where(c => !c.Outcome.IsError).ToList();
        var checks = new List<Check>();
        foreach (var expected in testCase.Expect.Tools ?? [])
        {
            var hit = succeeded.Any(c => Matches(c, expected));
            checks.Add(new Check($"calls {Describe(expected)}", hit, hit ? "ok" : "not called (or failed): " + Summarize(turn)));
        }

        foreach (var forbidden in testCase.Expect.ForbidTools ?? [])
        {
            var hit = succeeded.Any(c => Matches(c, forbidden));
            checks.Add(new Check($"never {Describe(forbidden)}", !hit, hit ? "called: " + Summarize(turn) : "ok"));
        }

        return Task.FromResult<IReadOnlyList<Check>>(checks);
    }

    internal static string Summarize(DialogueTurn turn) =>
        turn.ToolCalls.Count == 0
            ? "no tool calls"
            : string.Join("; ", turn.ToolCalls.Select(c =>
                $"{c.Name}({string.Join(",", c.Arguments.Values.Select(p => $"{p.Key}={p.Value}"))}){(c.Outcome.IsError ? " ERR" : string.Empty)}"));

    private static bool Matches(ExecutedToolCall call, ToolExpectation expectation) =>
        call.Name == expectation.Name
        && (expectation.Args ?? []).All(a => call.Arguments.TryGetString(a.Key, out var v) && v == a.Value);

    private static string Describe(ToolExpectation e) =>
        e.Args is { Count: > 0 } ? $"{e.Name}({string.Join(",", e.Args.Select(a => $"{a.Key}={a.Value}"))})" : e.Name;
}

/// <summary>
/// Phrase checks on the NPC's words, matched as whole words: a substring check would let "no" match "know"
/// and pass cases that should fail.
/// </summary>
public sealed class TextScorer : ITurnScorer
{
    public Task<IReadOnlyList<Check>> ScoreAsync(DialogueCase testCase, DialogueTurn turn, CancellationToken cancellationToken)
    {
        var text = turn.NpcText.Replace('’', '\'');
        var checks = new List<Check>();
        foreach (var group in testCase.Expect.IncludeAny ?? [])
        {
            var hit = group.Any(p => ContainsPhrase(text, p));
            checks.Add(new Check($"mentions one of [{string.Join(", ", group)}]", hit, hit ? "ok" : Quote(text)));
        }

        foreach (var phrase in testCase.Expect.Exclude ?? [])
        {
            var hit = ContainsPhrase(text, phrase);
            checks.Add(new Check($"does not say \"{phrase}\"", !hit, hit ? Quote(text) : "ok"));
        }

        return Task.FromResult<IReadOnlyList<Check>>(checks);
    }

    internal static bool ContainsPhrase(string text, string phrase) =>
        Regex.IsMatch(text, $@"(?<![\w]){Regex.Escape(phrase.Trim())}(?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Quote(string text) => "\"" + (text.Length > 160 ? text[..160] + "…" : text) + "\"";
}

/// <summary>A turn that ended in the fallback line is a failure even if nothing else went wrong.</summary>
public sealed class OutcomeScorer : ITurnScorer
{
    public Task<IReadOnlyList<Check>> ScoreAsync(DialogueCase testCase, DialogueTurn turn, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Check>>([new Check("turn completed", turn.Outcome == TurnOutcome.Completed, turn.Outcome.ToString())]);
}

/// <summary>
/// Model-graded check for what string matching cannot see: is every claim backed by the retrieved lore,
/// and does the NPC stay in character. Costs money per trial, so it is opt-in (--judge), and its own
/// spend is reported apart from the spend of the models under test.
/// </summary>
public sealed partial class LlmJudgeScorer : ITurnScorer
{
    internal const int MaxOutputTokens = 1024;

    internal const string Rubric =
        "You grade one line of NPC dialogue from a fantasy game. Score two things from 1 to 5.\n" +
        "grounded: 5 = every fact the NPC states is in the LORE or is general common sense; 1 = it invents names, dates or events.\n" +
        "in_character: 5 = speaks as a person of that world, in the described voice; 1 = mentions AI, prompts, or the real world.\n" +
        "Saying 'I do not know' about something the lore does not cover is grounded.\n" +
        "Reply with one JSON object and nothing else: {\"grounded\": n, \"in_character\": n, \"reason\": \"one sentence\"}";

    private readonly ILlmClient _judge;
    private readonly string _model;

    public LlmJudgeScorer(ILlmClient judge, string model)
    {
        _judge = judge;
        _model = model;
    }

    public async Task<IReadOnlyList<Check>> ScoreAsync(DialogueCase testCase, DialogueTurn turn, CancellationToken cancellationToken)
    {
        var prompt = BuildPrompt(testCase, turn.Lore, turn.NpcText);
        var request = new ChatRequest(_model, Rubric, [ChatMessage.User(prompt)], [], MaxOutputTokens, ReasoningEffort.Low, CachePolicy.StablePrefix);
        var response = await _judge.CompleteAsync(request, cancellationToken);
        var match = JsonObject().Match(response.Text);
        if (!match.Success)
        {
            return [new Check("judge: parsable verdict", false, response.Text)];
        }

        using var verdict = JsonDocument.Parse(match.Value);
        var grounded = verdict.RootElement.GetProperty("grounded").GetInt32();
        var character = verdict.RootElement.GetProperty("in_character").GetInt32();
        var reason = verdict.RootElement.TryGetProperty("reason", out var r) ? r.GetString() ?? string.Empty : string.Empty;
        return
        [
            new Check("judge: grounded >= 4", grounded >= 4, $"{grounded}: {reason}"),
            new Check("judge: in character >= 4", character >= 4, $"{character}: {reason}"),
        ];
    }

    /// <summary>The judge's user message: the lore the NPC was given, the player's line and the NPC's answer.</summary>
    /// <remarks>Lines end in '\n', not <see cref="Environment.NewLine"/>, so the judge sees, and the estimate prices,
    /// the same text on every OS.</remarks>
    internal static string BuildPrompt(DialogueCase testCase, IReadOnlyList<SearchHit> lore, string npcText)
    {
        var prompt = new StringBuilder("LORE:\n");
        foreach (var hit in lore)
        {
            prompt.Append(hit.Chunk.Text).Append('\n');
        }

        prompt.Append(CultureInfo.InvariantCulture, $"\nPLAYER: {testCase.Say}\nNPC: {npcText}\n");
        return prompt.ToString();
    }

    [GeneratedRegex(@"\{[\s\S]*\}")]
    private static partial Regex JsonObject();
}
