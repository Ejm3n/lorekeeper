using System;

namespace Lorekeeper.Core.Cost
{
    /// <summary>USD per one million tokens for each token kind.</summary>
    public sealed class PriceTier
    {
        public PriceTier(decimal inputPerMTok, decimal outputPerMTok, decimal cacheReadPerMTok, decimal cacheWritePerMTok)
        {
            if (inputPerMTok < 0 || outputPerMTok < 0 || cacheReadPerMTok < 0 || cacheWritePerMTok < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(inputPerMTok), "Prices cannot be negative.");
            }

            InputPerMTok = inputPerMTok;
            OutputPerMTok = outputPerMTok;
            CacheReadPerMTok = cacheReadPerMTok;
            CacheWritePerMTok = cacheWritePerMTok;
        }

        public decimal InputPerMTok { get; }

        public decimal OutputPerMTok { get; }

        public decimal CacheReadPerMTok { get; }

        /// <summary>Anthropic bills cache writes at a premium; for OpenAI this equals the input price.</summary>
        public decimal CacheWritePerMTok { get; }
    }

    /// <summary>
    /// Price of one model. Some models switch to a higher tier once the prompt is longer than a threshold
    /// (for example Claude Haiku 5.5 above 100K tokens, OpenAI models above 272K).
    /// </summary>
    public sealed class ModelPrice
    {
        public ModelPrice(string modelId, PriceTier standard, long? longContextThresholdTokens = null, PriceTier? longContext = null)
        {
            ModelId = string.IsNullOrEmpty(modelId) ? throw new ArgumentException("Model id is required.", nameof(modelId)) : modelId;
            Standard = standard ?? throw new ArgumentNullException(nameof(standard));
            if (longContextThresholdTokens.HasValue != (longContext != null))
            {
                throw new ArgumentException("A long-context threshold and a long-context tier come together.", nameof(longContext));
            }

            LongContextThresholdTokens = longContextThresholdTokens;
            LongContext = longContext;
        }

        public string ModelId { get; }

        public PriceTier Standard { get; }

        public long? LongContextThresholdTokens { get; }

        public PriceTier? LongContext { get; }

        public PriceTier TierFor(long promptTokens) =>
            LongContext != null && LongContextThresholdTokens.HasValue && promptTokens > LongContextThresholdTokens.Value
                ? LongContext
                : Standard;
    }
}
