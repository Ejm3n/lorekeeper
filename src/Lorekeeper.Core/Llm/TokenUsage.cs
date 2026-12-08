using System;

namespace Lorekeeper.Core.Llm
{
    /// <summary>
    /// Normalised token counts. Vendors report usage differently, adapters convert to this shape:
    /// <list type="bullet">
    /// <item>Anthropic: <c>input_tokens</c> already excludes cache reads and writes.</item>
    /// <item>OpenAI: <c>prompt_tokens</c> includes <c>cached_tokens</c>, so the adapter subtracts them.</item>
    /// </list>
    /// Each field is billed at its own rate, see <see cref="Cost.CostCalculator"/>.
    /// </summary>
    public readonly struct TokenUsage : IEquatable<TokenUsage>
    {
        public static readonly TokenUsage Zero = new TokenUsage(0, 0);

        public TokenUsage(long inputTokens, long outputTokens, long cacheReadTokens = 0, long cacheWriteTokens = 0)
        {
            if (inputTokens < 0 || outputTokens < 0 || cacheReadTokens < 0 || cacheWriteTokens < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(inputTokens), "Token counts cannot be negative.");
            }

            InputTokens = inputTokens;
            OutputTokens = outputTokens;
            CacheReadTokens = cacheReadTokens;
            CacheWriteTokens = cacheWriteTokens;
        }

        /// <summary>Uncached input tokens, billed at the base input rate.</summary>
        public long InputTokens { get; }

        /// <summary>Generated tokens, including hidden reasoning tokens.</summary>
        public long OutputTokens { get; }

        /// <summary>Input tokens served from the prompt cache (cheap).</summary>
        public long CacheReadTokens { get; }

        /// <summary>Input tokens written to the prompt cache (Anthropic bills a premium; OpenAI does not report them).</summary>
        public long CacheWriteTokens { get; }

        /// <summary>Everything the model read: the size of the prompt.</summary>
        public long PromptTokens => InputTokens + CacheReadTokens + CacheWriteTokens;

        /// <summary>Share of the prompt that came from cache, 0..1.</summary>
        public double CacheReadShare => PromptTokens == 0 ? 0 : (double)CacheReadTokens / PromptTokens;

        public static TokenUsage operator +(TokenUsage left, TokenUsage right) => Add(left, right);

        public static bool operator ==(TokenUsage left, TokenUsage right) => left.Equals(right);

        public static bool operator !=(TokenUsage left, TokenUsage right) => !left.Equals(right);

        public static TokenUsage Add(TokenUsage left, TokenUsage right) => new TokenUsage(
            left.InputTokens + right.InputTokens,
            left.OutputTokens + right.OutputTokens,
            left.CacheReadTokens + right.CacheReadTokens,
            left.CacheWriteTokens + right.CacheWriteTokens);

        public bool Equals(TokenUsage other) =>
            InputTokens == other.InputTokens
            && OutputTokens == other.OutputTokens
            && CacheReadTokens == other.CacheReadTokens
            && CacheWriteTokens == other.CacheWriteTokens;

        public override bool Equals(object? obj) => obj is TokenUsage other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens);

        public override string ToString() =>
            $"in={InputTokens} out={OutputTokens} cache_read={CacheReadTokens} cache_write={CacheWriteTokens}";
    }
}
