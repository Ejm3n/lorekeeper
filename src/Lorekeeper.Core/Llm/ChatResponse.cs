using System;
using System.Collections.Generic;
using System.Text;

namespace Lorekeeper.Core.Llm
{
    public enum StopReason
    {
        EndTurn,
        ToolUse,
        MaxTokens,
        Refusal,
        Other,
    }

    public sealed class ChatResponse
    {
        public ChatResponse(IReadOnlyList<ContentBlock> content, StopReason stopReason, TokenUsage usage, string model, TimeSpan latency)
        {
            Content = content ?? throw new ArgumentNullException(nameof(content));
            StopReason = stopReason;
            Usage = usage;
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Latency = latency;
        }

        public IReadOnlyList<ContentBlock> Content { get; }

        public StopReason StopReason { get; }

        public TokenUsage Usage { get; }

        /// <summary>The concrete model that served the request (aliases are already resolved).</summary>
        public string Model { get; }

        public TimeSpan Latency { get; }

        public string Text
        {
            get
            {
                var builder = new StringBuilder();
                foreach (var block in Content)
                {
                    if (block is TextBlock text)
                    {
                        if (builder.Length > 0)
                        {
                            builder.Append('\n');
                        }

                        builder.Append(text.Text);
                    }
                }

                return builder.ToString();
            }
        }

        public IReadOnlyList<ToolCallBlock> ToolCalls
        {
            get
            {
                var calls = new List<ToolCallBlock>();
                foreach (var block in Content)
                {
                    if (block is ToolCallBlock call)
                    {
                        calls.Add(call);
                    }
                }

                return calls;
            }
        }
    }
}
