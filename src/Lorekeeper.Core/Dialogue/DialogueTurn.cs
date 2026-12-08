using System;
using System.Collections.Generic;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Tools;

namespace Lorekeeper.Core.Dialogue
{
    public enum TurnOutcome
    {
        Completed,

        /// <summary>The model kept calling tools past the round limit; the NPC said its fallback line.</summary>
        ToolRoundLimit,

        /// <summary>The provider refused; the NPC said its fallback line.</summary>
        Refused,

        /// <summary>Output hit max tokens; the text may be cut.</summary>
        Truncated,
    }

    public sealed class ExecutedToolCall
    {
        public ExecutedToolCall(string name, ToolArguments arguments, ToolOutcome outcome)
        {
            Name = name;
            Arguments = arguments;
            Outcome = outcome;
        }

        public string Name { get; }

        public ToolArguments Arguments { get; }

        public ToolOutcome Outcome { get; }
    }

    /// <summary>Everything one player line cost and produced: what evals score and what telemetry logs.</summary>
    public sealed class DialogueTurn
    {
        public DialogueTurn(
            string npcText,
            TurnOutcome outcome,
            IReadOnlyList<ExecutedToolCall> toolCalls,
            IReadOnlyList<SearchHit> lore,
            TokenUsage usage,
            IReadOnlyList<string> models,
            int llmCalls,
            TimeSpan latency)
        {
            NpcText = npcText;
            Outcome = outcome;
            ToolCalls = toolCalls;
            Lore = lore;
            Usage = usage;
            Models = models;
            LlmCalls = llmCalls;
            Latency = latency;
        }

        public string NpcText { get; }

        public TurnOutcome Outcome { get; }

        public IReadOnlyList<ExecutedToolCall> ToolCalls { get; }

        public IReadOnlyList<SearchHit> Lore { get; }

        public TokenUsage Usage { get; }

        /// <summary>Concrete model per LLM call, in order (needed to price the turn).</summary>
        public IReadOnlyList<string> Models { get; }

        public int LlmCalls { get; }

        public TimeSpan Latency { get; }
    }
}
