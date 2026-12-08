using System;
using System.Threading;
using System.Threading.Tasks;

namespace Lorekeeper.Core.Llm
{
    /// <summary>
    /// The only door to a language model. Vendor adapters, the gateway client, decorators
    /// (retry, metering) and test fakes all implement it, so they compose freely.
    /// </summary>
    public interface ILlmClient
    {
        Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);
    }

    /// <summary>A failed model call. <see cref="IsTransient"/> tells decorators whether a retry can help.</summary>
    public class LlmException : Exception
    {
        public LlmException()
        {
        }

        public LlmException(string message)
            : base(message)
        {
        }

        public LlmException(string message, Exception innerException)
            : base(message, innerException)
        {
        }

        public LlmException(string message, bool isTransient, TimeSpan? retryAfter = null, Exception? innerException = null)
            : base(message, innerException)
        {
            IsTransient = isTransient;
            RetryAfter = retryAfter;
        }

        /// <summary>Rate limits, overload, timeouts and 5xx are transient. Bad requests and auth errors are not.</summary>
        public bool IsTransient { get; }

        /// <summary>Server hint (Retry-After header), if any.</summary>
        public TimeSpan? RetryAfter { get; }
    }

    /// <summary>A spending limit was reached. Never transient: retrying only spends more.</summary>
    public sealed class BudgetExceededException : LlmException
    {
        public BudgetExceededException()
        {
        }

        public BudgetExceededException(string message)
            : base(message, isTransient: false)
        {
        }

        public BudgetExceededException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
