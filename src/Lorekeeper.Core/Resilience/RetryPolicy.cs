using System;

namespace Lorekeeper.Core.Resilience
{
    /// <summary>
    /// Exponential backoff with "full jitter": delay = random(0, min(cap, base * 2^retry)).
    /// Jitter spreads retries of many clients over time, so a rate-limited provider
    /// is not hit by a synchronised wave of retries.
    /// </summary>
    public sealed class RetryPolicy
    {
        public RetryPolicy(int maxAttempts, TimeSpan baseDelay, TimeSpan maxDelay)
        {
            if (maxAttempts < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxAttempts), "At least one attempt is required.");
            }

            if (baseDelay < TimeSpan.Zero || maxDelay < baseDelay)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDelay), "Expected 0 <= baseDelay <= maxDelay.");
            }

            MaxAttempts = maxAttempts;
            BaseDelay = baseDelay;
            MaxDelay = maxDelay;
        }

        public static RetryPolicy Default { get; } = new RetryPolicy(3, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(8));

        /// <summary>Total attempts including the first one.</summary>
        public int MaxAttempts { get; }

        public TimeSpan BaseDelay { get; }

        public TimeSpan MaxDelay { get; }

        /// <param name="retryNumber">1 for the first retry, 2 for the second, and so on.</param>
        /// <param name="unitRandom">A sample from [0, 1).</param>
        /// <param name="serverHint">Retry-After from the server; never wait less than it.</param>
        public TimeSpan ComputeDelay(int retryNumber, double unitRandom, TimeSpan? serverHint = null)
        {
            if (retryNumber < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(retryNumber));
            }

            // Cap the exponent so 2^n cannot overflow for large retry counts.
            var exponent = Math.Min(retryNumber - 1, 30);
            var ceilingMs = Math.Min(MaxDelay.TotalMilliseconds, BaseDelay.TotalMilliseconds * Math.Pow(2, exponent));
            var jittered = TimeSpan.FromMilliseconds(ceilingMs * Math.Max(0, Math.Min(unitRandom, 1)));
            return serverHint.HasValue && serverHint.Value > jittered ? serverHint.Value : jittered;
        }
    }
}
