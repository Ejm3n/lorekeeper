using System.Text.RegularExpressions;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;

namespace Lorekeeper.Evals.Dialogue;

/// <summary>
/// A deterministic stand-in for a model, so CI can run the whole eval harness (agent loop, tools,
/// scorers, cost accounting, report) without keys or spend. Its pass rate measures the harness,
/// never a model; reports label it as such.
/// </summary>
public sealed partial class OfflineLlmClient : ILlmClient
{
    public const string ModelId = "offline-fake";

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var last = request.Messages[^1];
        ContentBlock[] content;
        var stop = StopReason.EndTurn;

        if (last.Content.OfType<ToolResultBlock>().Any())
        {
            content = [new TextBlock("There. It is done, traveller.")];
        }
        else
        {
            var turn = last.Content.OfType<TextBlock>().Select(t => t.Text).FirstOrDefault() ?? string.Empty;
            var player = PlayerTag().Match(turn).Groups[1].Value;
            if (Hungry().IsMatch(player) && request.ToolChoice == ToolChoice.Auto)
            {
                content =
                [
                    new TextBlock("Sit, eat."),
                    new ToolCallBlock("offline-1", "give_item", new ToolArguments(new Dictionary<string, object?> { ["item_id"] = "salt-bread" })),
                ];
                stop = StopReason.ToolUse;
            }
            else
            {
                var source = SourceTag().Match(turn).Groups[1].Value.Trim();
                var firstSentence = source.Split('\n').Skip(1).FirstOrDefault()?.Split(". ")[0] ?? "I do not know";
                content = [new TextBlock("The ledgers say: " + firstSentence.TrimEnd('.') + ".")];
            }
        }

        var tokens = HeuristicTokenEstimator.Instance;
        var promptTokens = tokens.Estimate(request.SystemPrompt)
                           + request.Messages.Sum(m => m.Content.OfType<TextBlock>().Sum(t => tokens.Estimate(t.Text)));
        var outputTokens = content.OfType<TextBlock>().Sum(t => tokens.Estimate(t.Text));
        return Task.FromResult(new ChatResponse(content, stop, new TokenUsage(promptTokens, outputTokens), ModelId, TimeSpan.Zero));
    }

    [GeneratedRegex(@"<player>([\s\S]*)</player>")]
    private static partial Regex PlayerTag();

    [GeneratedRegex(@"<source[^>]*>([\s\S]*?)</source>")]
    private static partial Regex SourceTag();

    [GeneratedRegex(@"\b(hungry|starving|eaten)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Hungry();
}
