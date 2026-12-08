using Lorekeeper.Core.Llm;

namespace Lorekeeper.Evals.Cost;

/// <summary>How each vendor's prompt cache behaves, as far as cost is concerned.</summary>
internal sealed record CacheRules(int MinPrefixTokens, bool ExplicitBreakpoints, int Granularity)
{
    public static CacheRules For(string model) =>
        model.StartsWith("claude-", StringComparison.Ordinal)
            ? new CacheRules(512, ExplicitBreakpoints: true, Granularity: 1) // breakpoints on system + last message
            : new CacheRules(1024, ExplicitBreakpoints: false, Granularity: 128); // automatic, 128-token steps

    /// <summary>
    /// Billing split of one call whose prompt starts with <paramref name="previouslyCached"/> tokens already in
    /// cache. With nothing cached this is also the most a prompt of that size can cost: every input token is
    /// either plain input or, behind an explicit breakpoint, a cache write.
    /// </summary>
    public TokenUsage Usage(int prompt, int previouslyCached, int output)
    {
        var read = previouslyCached >= MinPrefixTokens ? Math.Min(previouslyCached, prompt) : 0;
        if (ExplicitBreakpoints)
        {
            // Everything up to the newest breakpoint (the end of the prompt) is written to cache;
            // the part already cached is read instead. Below the minimum nothing is cached at all.
            var write = prompt >= MinPrefixTokens ? prompt - read : 0;
            return new TokenUsage(prompt - read - write, output, read, write);
        }

        // Automatic caching: no write premium, uncached tokens are plain input.
        return new TokenUsage(prompt - read, output, read);
    }

    /// <summary>How much of a prompt of this size the next call can read from cache.</summary>
    public int CachedAfter(int prompt) =>
        prompt < MinPrefixTokens ? 0 : prompt / Granularity * Granularity;
}
