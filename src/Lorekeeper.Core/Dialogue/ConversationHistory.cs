using System;
using System.Collections.Generic;
using System.Linq;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;

namespace Lorekeeper.Core.Dialogue
{
    /// <summary>
    /// Append-only conversation with a token budget.
    /// <para>
    /// Cache economics drive the design. Prompt caching is a prefix match, so the window may only change
    /// at its start, and rarely. When the history outgrows <c>maxTokens</c>, whole exchanges are dropped
    /// until it is down to <c>trimToRatio * maxTokens</c>: one cache miss buys many turns of stable prefix,
    /// instead of a miss on every turn that a one-exchange sliding window would cause.
    /// </para>
    /// Exchanges are dropped whole, so a tool call is never separated from its tool result.
    /// </summary>
    public sealed class ConversationHistory
    {
        private readonly ITokenEstimator _tokens;
        private readonly int _maxTokens;
        private readonly double _trimToRatio;
        private readonly List<ChatMessage> _messages = new List<ChatMessage>();
        private int _windowStart;

        public ConversationHistory(ITokenEstimator tokens, int maxTokens, double trimToRatio = 0.6)
        {
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
            _maxTokens = maxTokens > 0 ? maxTokens : throw new ArgumentOutOfRangeException(nameof(maxTokens));
            _trimToRatio = trimToRatio > 0 && trimToRatio <= 1 ? trimToRatio : throw new ArgumentOutOfRangeException(nameof(trimToRatio));
        }

        /// <summary>Messages ever appended, including the ones that fell out of the window.</summary>
        public int TotalMessages => _messages.Count;

        /// <summary>How many times the window start moved. Each move costs one prompt-cache miss.</summary>
        public int Trims { get; private set; }

        public void Append(ChatMessage message)
        {
            _messages.Add(message ?? throw new ArgumentNullException(nameof(message)));
        }

        public IReadOnlyList<ChatMessage> Window()
        {
            var sizes = _messages.Skip(_windowStart).Select(Estimate).ToList();
            var total = sizes.Sum();
            if (total > _maxTokens)
            {
                var target = _maxTokens * _trimToRatio;
                var lastExchange = LastExchangeStart();
                var start = _windowStart;
                while (total > target)
                {
                    var next = NextExchangeStart(start + 1);
                    if (next < 0 || next > lastExchange)
                    {
                        break;
                    }

                    for (var i = start; i < next; i++)
                    {
                        total -= sizes[i - _windowStart];
                    }

                    start = next;
                }

                if (start != _windowStart)
                {
                    _windowStart = start;
                    Trims++;
                }
            }

            return _messages.Skip(_windowStart).ToList();
        }

        internal int Estimate(ChatMessage message)
        {
            var total = 4; // role and framing overhead
            foreach (var block in message.Content)
            {
                switch (block)
                {
                    case TextBlock text:
                        total += _tokens.Estimate(text.Text);
                        break;
                    case ToolCallBlock call:
                        total += _tokens.Estimate(call.Name) + call.Arguments.Values.Sum(p => _tokens.Estimate(p.Key + ": " + p.Value));
                        break;
                    case ToolResultBlock result:
                        total += _tokens.Estimate(result.Content);
                        break;
                    case OpaqueBlock opaque:
                        total += opaque.Fields.Values.Sum(_tokens.Estimate);
                        break;
                }
            }

            return total;
        }

        private int NextExchangeStart(int from)
        {
            for (var i = from; i < _messages.Count; i++)
            {
                if (_messages[i].StartsExchange)
                {
                    return i;
                }
            }

            return -1;
        }

        private int LastExchangeStart()
        {
            for (var i = _messages.Count - 1; i >= 0; i--)
            {
                if (_messages[i].StartsExchange)
                {
                    return i;
                }
            }

            return 0;
        }
    }
}
