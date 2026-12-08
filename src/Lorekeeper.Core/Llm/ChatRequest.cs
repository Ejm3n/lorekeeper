using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Llm
{
    /// <summary>How much the model may think before answering. Maps to vendor effort settings.</summary>
    public enum ReasoningEffort
    {
        /// <summary>Leave the vendor default in place.</summary>
        Default,
        Low,
        Medium,
        High,
    }

    /// <summary>Where the adapter may place prompt-cache breakpoints.</summary>
    public enum CachePolicy
    {
        None,

        /// <summary>Cache tools + system prompt only.</summary>
        StablePrefix,

        /// <summary>Cache tools + system prompt, and the conversation up to the latest message.</summary>
        StablePrefixAndHistory,
    }

    public enum ToolChoice
    {
        /// <summary>The model decides whether to call a tool.</summary>
        Auto,

        /// <summary>Tools stay defined (so the cached prefix is unchanged) but the model must answer in words.</summary>
        None,
    }

    public sealed class ChatRequest
    {
        public ChatRequest(
            string model,
            string systemPrompt,
            IReadOnlyList<ChatMessage> messages,
            IReadOnlyList<ToolSpec> tools,
            int maxOutputTokens,
            ReasoningEffort effort = ReasoningEffort.Default,
            CachePolicy cachePolicy = CachePolicy.StablePrefixAndHistory,
            ToolChoice toolChoice = ToolChoice.Auto)
        {
            Model = string.IsNullOrEmpty(model) ? throw new ArgumentException("Model is required.", nameof(model)) : model;
            SystemPrompt = systemPrompt ?? throw new ArgumentNullException(nameof(systemPrompt));
            Messages = messages ?? throw new ArgumentNullException(nameof(messages));
            Tools = tools ?? throw new ArgumentNullException(nameof(tools));
            MaxOutputTokens = maxOutputTokens > 0 ? maxOutputTokens : throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
            Effort = effort;
            CachePolicy = cachePolicy;
            ToolChoice = toolChoice;
        }

        /// <summary>Concrete model id, or a route alias the gateway resolves (for example <c>npc-dialogue</c>).</summary>
        public string Model { get; }

        public string SystemPrompt { get; }

        public IReadOnlyList<ChatMessage> Messages { get; }

        public IReadOnlyList<ToolSpec> Tools { get; }

        public int MaxOutputTokens { get; }

        public ReasoningEffort Effort { get; }

        public CachePolicy CachePolicy { get; }

        public ToolChoice ToolChoice { get; }

        public ChatRequest WithModel(string model, ReasoningEffort effort) =>
            new ChatRequest(model, SystemPrompt, Messages, Tools, MaxOutputTokens, effort, CachePolicy, ToolChoice);
    }
}
