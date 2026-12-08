using Lorekeeper.Core.Llm;

namespace Lorekeeper.Core.Cost
{
    /// <summary>
    /// cost = input * p_in + cache_write * p_write + cache_read * p_read + output * p_out (all per 1M tokens).
    /// Output usually costs 5x input, and cache reads 0.05-0.1x input, which is why the dialogue
    /// loop keeps answers short and the prompt prefix stable.
    /// </summary>
    public static class CostCalculator
    {
        private const decimal TokensPerUnit = 1_000_000m;

        public static decimal Calculate(TokenUsage usage, ModelPrice price)
        {
            var tier = price.TierFor(usage.PromptTokens);
            return ((usage.InputTokens * tier.InputPerMTok)
                    + (usage.CacheWriteTokens * tier.CacheWritePerMTok)
                    + (usage.CacheReadTokens * tier.CacheReadPerMTok)
                    + (usage.OutputTokens * tier.OutputPerMTok)) / TokensPerUnit;
        }
    }
}
