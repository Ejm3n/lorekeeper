using System;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// ~4 characters per token for English prose. Good enough for chunk sizing and history budgets,
    /// where only relative sizes matter. Billing never uses it: real counts come from the API's usage
    /// fields (or the count_tokens endpoint), and reports say which numbers are estimates.
    /// </summary>
    public sealed class HeuristicTokenEstimator : ITokenEstimator
    {
        public static readonly HeuristicTokenEstimator Instance = new HeuristicTokenEstimator();

        private const double CharsPerToken = 4.0;

        public int Estimate(string text) => string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / CharsPerToken);
    }
}
