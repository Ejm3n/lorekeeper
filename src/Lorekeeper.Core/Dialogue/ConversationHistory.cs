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
    /// <para>
    /// Exchanges are dropped whole, so a tool call is never separated from its tool result.
    /// </para>
    /// <para>
    /// Signed reasoning (<see cref="OpaqueBlock"/>) is bound to everything sent before it, so dropping earlier
    /// exchanges invalidates every reasoning block still in the window, and a provider that checks the binding
    /// rejects the request. When the window start moves, the reasoning of every message already appended leaves
    /// the window; messages appended later keep theirs, since they were produced after the move. A trim already
    /// costs a cache miss, so this costs nothing more.
    /// </para>
    /// </summary>
    public sealed class ConversationHistory
    {
        private readonly ITokenEstimator _tokens;
        private readonly int _maxTokens;
        private readonly double _trimToRatio;
        private readonly List<ChatMessage> _messages = new List<ChatMessage>();
        private int _windowStart;

        // Messages before this index were sent with an earlier window start, so their reasoning is no longer valid.
        private int _reasoningValidFrom;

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
            var window = View();
            var sizes = window.Select(Estimate).ToList();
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
                    _reasoningValidFrom = _messages.Count;
                    Trims++;
                    window = View();
                }
            }

            return window;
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

        /// <summary>The messages from the window start, without the reasoning an earlier trim invalidated.</summary>
        private List<ChatMessage> View()
        {
            var view = new List<ChatMessage>(_messages.Count - _windowStart);
            for (var i = _windowStart; i < _messages.Count; i++)
            {
                view.Add(i < _reasoningValidFrom ? WithoutReasoning(_messages[i]) : _messages[i]);
            }

            return view;
        }

        private static ChatMessage WithoutReasoning(ChatMessage message)
        {
            var kept = message.Content.Where(b => !(b is OpaqueBlock)).ToList();

            // A message cannot be empty, so one that is nothing but reasoning stays as it is.
            return kept.Count == message.Content.Count || kept.Count == 0 ? message : new ChatMessage(message.Role, kept);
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
