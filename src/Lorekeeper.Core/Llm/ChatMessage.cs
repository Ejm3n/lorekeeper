using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Llm
{
    public enum ChatRole
    {
        User,
        Assistant,
    }

    public sealed class ChatMessage
    {
        public ChatMessage(ChatRole role, IReadOnlyList<ContentBlock> content)
        {
            Role = role;
            Content = content ?? throw new ArgumentNullException(nameof(content));
            if (content.Count == 0)
            {
                throw new ArgumentException("A message needs at least one content block.", nameof(content));
            }
        }

        public ChatRole Role { get; }

        public IReadOnlyList<ContentBlock> Content { get; }

        public static ChatMessage User(string text) => new ChatMessage(ChatRole.User, new ContentBlock[] { new TextBlock(text) });

        public static ChatMessage Assistant(string text) => new ChatMessage(ChatRole.Assistant, new ContentBlock[] { new TextBlock(text) });

        /// <summary>True for a user message that carries player speech, false for a tool-results-only message.</summary>
        public bool StartsExchange
        {
            get
            {
                if (Role != ChatRole.User)
                {
                    return false;
                }

                foreach (var block in Content)
                {
                    if (block is TextBlock)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}
