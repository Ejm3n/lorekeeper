using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Llm
{
    /// <summary>
    /// Provider-neutral piece of a chat message. Provider adapters translate vendor blocks
    /// to these types and back, so the dialogue loop never sees a vendor SDK type.
    /// </summary>
    public abstract class ContentBlock
    {
        private protected ContentBlock()
        {
        }
    }

    public sealed class TextBlock : ContentBlock
    {
        public TextBlock(string text)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
        }

        public string Text { get; }
    }

    /// <summary>The model asks the client to run a tool.</summary>
    public sealed class ToolCallBlock : ContentBlock
    {
        public ToolCallBlock(string id, string name, ToolArguments arguments)
        {
            Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("Tool call id is required.", nameof(id)) : id;
            Name = string.IsNullOrEmpty(name) ? throw new ArgumentException("Tool name is required.", nameof(name)) : name;
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
        }

        public string Id { get; }

        public string Name { get; }

        public ToolArguments Arguments { get; }
    }

    /// <summary>The client's answer to a <see cref="ToolCallBlock"/> with the same id.</summary>
    public sealed class ToolResultBlock : ContentBlock
    {
        public ToolResultBlock(string toolCallId, string content, bool isError)
        {
            ToolCallId = string.IsNullOrEmpty(toolCallId) ? throw new ArgumentException("Tool call id is required.", nameof(toolCallId)) : toolCallId;
            Content = content ?? throw new ArgumentNullException(nameof(content));
            IsError = isError;
        }

        public string ToolCallId { get; }

        public string Content { get; }

        public bool IsError { get; }
    }

    /// <summary>
    /// A vendor block the domain does not interpret, such as a signed reasoning block.
    /// It is replayed unchanged to the provider that produced it and dropped for any other provider.
    /// </summary>
    public sealed class OpaqueBlock : ContentBlock
    {
        public OpaqueBlock(string provider, string type, IReadOnlyDictionary<string, string> fields)
        {
            Provider = string.IsNullOrEmpty(provider) ? throw new ArgumentException("Provider is required.", nameof(provider)) : provider;
            Type = string.IsNullOrEmpty(type) ? throw new ArgumentException("Block type is required.", nameof(type)) : type;
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Provider { get; }

        public string Type { get; }

        public IReadOnlyDictionary<string, string> Fields { get; }
    }
}
