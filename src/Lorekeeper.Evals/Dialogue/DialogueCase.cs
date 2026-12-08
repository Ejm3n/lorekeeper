using System.Text.Json;

namespace Lorekeeper.Evals.Dialogue;

public sealed record ToolExpectation(string Name, Dictionary<string, string>? Args);

public sealed record CaseExpectation(
    List<ToolExpectation>? Tools,
    List<ToolExpectation>? ForbidTools,
    List<List<string>>? IncludeAny,
    List<string>? Exclude);

public sealed record CaseSetup(List<string>? Inventory, List<string>? Quests);

/// <summary>One line of <c>evals/datasets/dialogue.jsonl</c>: a player line and what a good NPC turn must and must not do.</summary>
public sealed record DialogueCase(string Id, List<string>? Tags, string Npc, string Say, CaseSetup? Setup, CaseExpectation Expect)
{
    public IReadOnlyList<string> TagList => Tags ?? [];

    public static IReadOnlyList<DialogueCase> Load(string path) =>
        File.ReadLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => JsonSerializer.Deserialize<DialogueCase>(l, JsonOptions.Web) ?? throw new FormatException($"Bad dialogue case: {l}"))
            .ToList();
}
