using System;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Core.Resilience
{
    /// <summary>Decorator: retries transient <see cref="LlmException"/>s according to a <see cref="RetryPolicy"/>.</summary>
    public sealed class RetryingLlmClient : ILlmClient
    {
        private readonly ILlmClient _inner;
        private readonly RetryPolicy _policy;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<double> _unitRandom;

        public RetryingLlmClient(
            ILlmClient inner,
            RetryPolicy policy,
            Func<TimeSpan, CancellationToken, Task>? delay = null,
            Func<double>? unitRandom = null)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            _delay = delay ?? Task.Delay;
            var random = new Random();
            _unitRandom = unitRandom ?? random.NextDouble;
        }

        public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await _inner.CompleteAsync(request, cancellationToken);
                }
                catch (LlmException ex) when (ex.IsTransient && attempt < _policy.MaxAttempts)
                {
                    var wait = _policy.ComputeDelay(attempt, _unitRandom(), ex.RetryAfter);
                    await _delay(wait, cancellationToken);
                }
            }
        }
    }
}
