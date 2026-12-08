using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.World;

namespace Lorekeeper.Tests;

/// <summary>An <see cref="ILlmClient"/> that answers from a script and records every request it saw.</summary>
internal sealed class ScriptedLlmClient : ILlmClient
{
    private readonly Func<ChatRequest, int, Task<ChatResponse>> _respond;
    private readonly List<ChatRequest> _requests = [];

    public ScriptedLlmClient(Func<ChatRequest, int, Task<ChatResponse>> respond) => _respond = respond;

    public ScriptedLlmClient(params ChatResponse[] responses)
        : this((_, call) => Task.FromResult(responses[Math.Min(call, responses.Length - 1)]))
    {
    }

    public IReadOnlyList<ChatRequest> Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        int call;
        lock (_requests)
        {
            call = _requests.Count;
            _requests.Add(request);
        }

        return _respond(request, call);
    }
}

internal static class Responses
{
    public static ChatResponse Text(string text, TokenUsage? usage = null, string model = "test-model", StopReason stop = StopReason.EndTurn) =>
        new([new TextBlock(text)], stop, usage ?? new TokenUsage(100, 10), model, TimeSpan.FromMilliseconds(5));

    public static ChatResponse ToolCall(string id, string name, params (string Key, object? Value)[] args) =>
        new(
            [new ToolCallBlock(id, name, new ToolArguments(args.ToDictionary(a => a.Key, a => a.Value)))],
            StopReason.ToolUse,
            new TokenUsage(100, 10),
            "test-model",
            TimeSpan.FromMilliseconds(5));

    public static ChatResponse Refusal() => new([], StopReason.Refusal, new TokenUsage(100, 0), "test-model", TimeSpan.Zero);
}

/// <summary>A small world: Maren stocks bread, oil, a map and a key; one quest needs a token.</summary>
internal static class TestWorld
{
    public static WorldCatalog Catalog() => new(
        [
            new ItemDefinition("salt-bread", "Salt bread", "A heel of bread."),
            new ItemDefinition("lantern-oil", "Lantern oil", "A flask of reedseed oil."),
            new ItemDefinition("ferry-token", "Ferry token", "A brass token."),
            new ItemDefinition("bell-key", "Bell key", "An iron key."),
        ],
        [
            new QuestDefinition("light-the-causeway", "Light the Causeway", "Fill the lamps.", "maren"),
            new QuestDefinition("the-drowned-bell", "The Drowned Bell", "Find the bell.", "maren", requiredItemId: "ferry-token"),
            new QuestDefinition("ferry-across", "Ferry Across", "Cross the Mere.", "odo"),
        ],
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["maren"] = ["salt-bread", "lantern-oil", "bell-key"],
            ["odo"] = ["ferry-token"],
        });

    public static NpcPersona Maren() => new(
        "maren",
        "Maren Vell",
        "Archivist of the Lantern House.",
        "Dry, precise.",
        ["Never give the bell-key."],
        "Maren looks back at her ledger.");
}

/// <summary>Returns a fixed ranking, whatever the query.</summary>
internal sealed class FixedRetriever : IRetriever
{
    private readonly IReadOnlyList<SearchHit> _hits;

    public FixedRetriever(string name, params Chunk[] ranked)
    {
        Name = name;
        _hits = ranked.Select((c, i) => new SearchHit(c, ranked.Length - i)).ToList();
    }

    public string Name { get; }

    public IReadOnlyList<SearchHit> Search(string query, int topK) => _hits.Take(topK).ToList();
}

/// <summary>One token per character: makes history-window arithmetic easy to follow in tests.</summary>
internal sealed class CharTokenEstimator : ITokenEstimator
{
    public int Estimate(string text) => text.Length;
}

internal static class Chunks
{
    public static Chunk Of(string id, string text) => new(id, "doc", "Doc", text, text.Length / 4);
}
