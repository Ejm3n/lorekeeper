using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Wire.Content;
using ModelContextProtocol.Server;

namespace Lorekeeper.Mcp;

/// <summary>
/// Read-only tools that give a coding agent the same view of the game the NPCs have: the production retriever,
/// the world catalog and the price table. Content is re-read on every call (it is a few kilobytes), so results
/// stay correct while an agent edits lore in the same session.
/// </summary>
[McpServerToolType]
public static class LoreTools
{
    // Relaxed escaping keeps "Title > Section" readable; the output goes to an agent, never into HTML.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [McpServerTool(Name = "search_lore", ReadOnly = true)]
    [Description("Search the game lore with the production retriever (the same chunks and ranking an NPC gets). " +
                 "Use it to check a fact before writing dialogue, eval cases or new lore.")]
    public static string SearchLore(
        FileContent content,
        [Description("A question or keywords, e.g. 'who rings the bell'.")] string query,
        [Description("How many chunks to return, 1-10.")] int topK = 3)
    {
        var hits = LoreIndex.Build(content.LoadLore()).Search(query, Math.Clamp(topK, 1, 10));
        return JsonSerializer.Serialize(
            hits.Select(h => new { id = h.Chunk.Id, heading = h.Chunk.Heading, score = Math.Round(h.Score, 3), tokens = h.Chunk.TokenEstimate, text = h.Chunk.Text }),
            Json);
    }

    [McpServerTool(Name = "get_world", ReadOnly = true)]
    [Description("The item and quest catalog, every NPC's rules and stock: what tools an NPC can call and with which ids.")]
    public static string GetWorld(FileContent content)
    {
        var world = content.LoadWorld();
        return JsonSerializer.Serialize(
            new
            {
                items = world.Catalog.Items.Select(i => new { i.Id, i.Name, i.Description }),
                quests = world.Catalog.Quests.Select(q => new { q.Id, q.Title, q.Summary, giver = q.GiverNpcId, requires = q.RequiredItemId }),
                npcs = world.Npcs.Select(n => new
                {
                    id = n.NpcId,
                    n.Name,
                    n.Description,
                    n.Rules,
                    stock = world.Catalog.NpcStock.TryGetValue(n.NpcId, out var stock) ? stock : [],
                }),
            },
            Json);
    }

    [McpServerTool(Name = "estimate_cost", ReadOnly = true)]
    [Description("Price one model call from config/pricing.json, including cache reads/writes and long-context tiers. " +
                 "Token counts are inputs; use estimate_tokens for a rough count of a text.")]
    public static string EstimateCost(
        FileContent content,
        [Description("Model id, e.g. claude-haiku-5-5 or gpt-6-luna.")] string model,
        [Description("Uncached input tokens.")] long inputTokens,
        [Description("Output tokens.")] long outputTokens,
        [Description("Input tokens read from the prompt cache.")] long cacheReadTokens = 0,
        [Description("Input tokens written to the prompt cache.")] long cacheWriteTokens = 0)
    {
        var prices = content.LoadPrices();
        if (!prices.TryGet(model, out var price))
        {
            return $"No price for '{model}'. Known models: {string.Join(", ", prices.Models.Select(m => m.ModelId))}.";
        }

        var usage = new TokenUsage(inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens);
        var tier = price.TierFor(usage.PromptTokens);
        return JsonSerializer.Serialize(
            new
            {
                model = price.ModelId,
                pricesAsOf = prices.AsOf,
                longContextTier = !ReferenceEquals(tier, price.Standard),
                usd = CostCalculator.Calculate(usage, price),
                perMTok = new { input = tier.InputPerMTok, output = tier.OutputPerMTok, cacheRead = tier.CacheReadPerMTok, cacheWrite = tier.CacheWritePerMTok },
            },
            Json);
    }

    [McpServerTool(Name = "estimate_tokens", ReadOnly = true)]
    [Description("Rough token count of a text (~4 characters per token), the same estimate the chunker and history window use. " +
                 "Use the provider's token counting endpoint when the exact number matters.")]
    public static int EstimateTokens([Description("Any text.")] string text) => HeuristicTokenEstimator.Instance.Estimate(text);
}
