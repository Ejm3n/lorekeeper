using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Tools;

namespace Lorekeeper.Core.Dialogue
{
    public sealed class NpcAgentOptions
    {
        public NpcAgentOptions(
            string model,
            int maxToolRounds = 3,
            int maxOutputTokens = 1024,
            int loreTopK = 3,
            ReasoningEffort effort = ReasoningEffort.Low)
        {
            Model = string.IsNullOrEmpty(model) ? throw new ArgumentException("Model is required.", nameof(model)) : model;
            MaxToolRounds = maxToolRounds >= 0 ? maxToolRounds : throw new ArgumentOutOfRangeException(nameof(maxToolRounds));
            MaxOutputTokens = maxOutputTokens;
            LoreTopK = loreTopK > 0 ? loreTopK : throw new ArgumentOutOfRangeException(nameof(loreTopK));
            Effort = effort;
        }

        /// <summary>A gateway route alias such as <c>npc-dialogue</c>, or a concrete model id in evals.</summary>
        public string Model { get; }

        /// <summary>
        /// Tool-call rounds allowed per player line; after them the model gets one words-only call.
        /// So a line costs at most <c>MaxToolRounds + 1</c> model calls, whatever the model does.
        /// </summary>
        public int MaxToolRounds { get; }

        /// <summary>A ceiling, not a target: unused output tokens are not billed, a cut answer is a bug.</summary>
        public int MaxOutputTokens { get; }

        /// <summary>Lore chunks injected per turn. ADR-0003 picks the value from recall vs. tokens.</summary>
        public int LoreTopK { get; }

        /// <summary>NPC small talk does not need deep reasoning; low effort keeps latency and output tokens down.</summary>
        public ReasoningEffort Effort { get; }
    }

    /// <summary>
    /// One NPC's dialogue loop: retrieve lore, ask the model, run requested tools, repeat until the model
    /// answers in words or the round limit is hit. The model proposes, <see cref="ToolRegistry"/> and the
    /// world rules decide. Not thread-safe by design: one player line at a time.
    /// </summary>
    public sealed class NpcAgent
    {
        private readonly ILlmClient _llm;
        private readonly IRetriever _lore;
        private readonly ToolRegistry _tools;
        private readonly ConversationHistory _history;
        private readonly NpcAgentOptions _options;
        private readonly string _systemPrompt;
        private int _busy;

        public NpcAgent(
            NpcPersona persona,
            ILlmClient llm,
            IRetriever lore,
            ToolRegistry tools,
            PromptBuilder prompts,
            ConversationHistory history,
            NpcAgentOptions options)
        {
            Persona = persona ?? throw new ArgumentNullException(nameof(persona));
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _lore = lore ?? throw new ArgumentNullException(nameof(lore));
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));
            _history = history ?? throw new ArgumentNullException(nameof(history));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _systemPrompt = (prompts ?? throw new ArgumentNullException(nameof(prompts))).BuildSystemPrompt(persona);
        }

        public NpcPersona Persona { get; }

        public string SystemPrompt => _systemPrompt;

        /// <summary>Answers one player line.</summary>
        /// <remarks>
        /// If a model call fails, the exception propagates and history records <see cref="NpcPersona.FallbackLine"/>
        /// as the NPC's answer, so callers should show that line. The next line then continues a valid conversation.
        /// </remarks>
        public async Task<DialogueTurn> RespondAsync(string playerText, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(playerText))
            {
                throw new ArgumentException("Player text is empty.", nameof(playerText));
            }

            if (Interlocked.Exchange(ref _busy, 1) == 1)
            {
                throw new InvalidOperationException($"{Persona.Name} is still answering the previous line.");
            }

            try
            {
                return await RunTurnAsync(playerText, cancellationToken);
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        private async Task<DialogueTurn> RunTurnAsync(string playerText, CancellationToken cancellationToken)
        {
            var clock = Stopwatch.StartNew();
            var lore = _lore.Search(playerText, _options.LoreTopK);
            _history.Append(ChatMessage.User(PromptBuilder.BuildUserTurn(playerText, lore)));

            var usage = TokenUsage.Zero;
            var models = new List<string>();
            var executed = new List<ExecutedToolCall>();

            for (var round = 0; ; round++)
            {
                var lastRound = round >= _options.MaxToolRounds;
                var request = new ChatRequest(
                    _options.Model,
                    _systemPrompt,
                    _history.Window(),
                    _tools.Specs,
                    _options.MaxOutputTokens,
                    _options.Effort,
                    CachePolicy.StablePrefixAndHistory,
                    lastRound ? ToolChoice.None : ToolChoice.Auto);
                ChatResponse response;
                try
                {
                    response = await _llm.CompleteAsync(request, cancellationToken);
                }
                catch
                {
                    // The player's line, and any tool results, are already in history. Close the exchange with the
                    // fallback line the caller shows instead, so history stays append-only, roles keep alternating,
                    // and the next turn still sees the tools that ran.
                    _history.Append(ChatMessage.Assistant(Persona.FallbackLine));
                    throw;
                }

                usage += response.Usage;
                models.Add(response.Model);

                if (response.StopReason == StopReason.Refusal || response.Content.Count == 0)
                {
                    return Finish(Persona.FallbackLine, TurnOutcome.Refused);
                }

                _history.Append(new ChatMessage(ChatRole.Assistant, response.Content));
                var calls = response.ToolCalls;
                if (calls.Count == 0)
                {
                    var outcome = response.StopReason == StopReason.MaxTokens ? TurnOutcome.Truncated : TurnOutcome.Completed;
                    return Finish(response.Text, outcome, appendToHistory: false);
                }

                // Every tool call gets exactly one result, all in a single message (parallel tool use).
                var results = new List<ContentBlock>(calls.Count);
                foreach (var call in calls)
                {
                    var toolOutcome = _tools.Execute(call);
                    executed.Add(new ExecutedToolCall(call.Name, call.Arguments, toolOutcome));
                    results.Add(new ToolResultBlock(call.Id, toolOutcome.Content, toolOutcome.IsError));
                }

                _history.Append(new ChatMessage(ChatRole.User, results));
                if (lastRound)
                {
                    // The model ignored "no tools" on the words-only call. The results are in history so the
                    // conversation stays valid; the player hears the fallback line.
                    return Finish(Persona.FallbackLine, TurnOutcome.ToolRoundLimit);
                }
            }

            DialogueTurn Finish(string text, TurnOutcome outcome, bool appendToHistory = true)
            {
                // Keep roles alternating: a fallback line is recorded as the NPC's answer.
                if (appendToHistory)
                {
                    _history.Append(ChatMessage.Assistant(text));
                }

                return new DialogueTurn(text, outcome, executed, lore, usage, models, models.Count, clock.Elapsed);
            }
        }
    }
}
