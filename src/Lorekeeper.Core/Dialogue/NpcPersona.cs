using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Dialogue
{
    /// <summary>Who an NPC is. Loaded from content/world/world.json, never hard-coded.</summary>
    public sealed class NpcPersona
    {
        public NpcPersona(string npcId, string name, string description, string voice, IReadOnlyList<string> rules, string fallbackLine)
        {
            NpcId = string.IsNullOrEmpty(npcId) ? throw new ArgumentException("NPC id is required.", nameof(npcId)) : npcId;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Voice = voice ?? throw new ArgumentNullException(nameof(voice));
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            FallbackLine = fallbackLine ?? throw new ArgumentNullException(nameof(fallbackLine));
        }

        public string NpcId { get; }

        public string Name { get; }

        /// <summary>One sentence: who they are and what they do in the village.</summary>
        public string Description { get; }

        /// <summary>How they talk.</summary>
        public string Voice { get; }

        /// <summary>When they help, give, refuse. Enforced again by the world rules.</summary>
        public IReadOnlyList<string> Rules { get; }

        /// <summary>Said when the model fails, refuses or loops; the game never shows an error to the player.</summary>
        public string FallbackLine { get; }
    }
}
