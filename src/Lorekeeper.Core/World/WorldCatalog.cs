using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.World
{
    public sealed class ItemDefinition
    {
        public ItemDefinition(string id, string name, string description)
        {
            Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("Item id is required.", nameof(id)) : id;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
        }

        public string Id { get; }

        public string Name { get; }

        public string Description { get; }
    }

    public sealed class QuestDefinition
    {
        public QuestDefinition(string id, string title, string summary, string giverNpcId, string? requiredItemId = null)
        {
            Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("Quest id is required.", nameof(id)) : id;
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Summary = summary ?? throw new ArgumentNullException(nameof(summary));
            GiverNpcId = giverNpcId ?? throw new ArgumentNullException(nameof(giverNpcId));
            RequiredItemId = requiredItemId;
        }

        public string Id { get; }

        public string Title { get; }

        public string Summary { get; }

        public string GiverNpcId { get; }

        /// <summary>The player must carry this item before the quest can start.</summary>
        public string? RequiredItemId { get; }
    }

    /// <summary>Static game data: what exists. Mutable state lives in <see cref="IGameWorld"/>.</summary>
    public sealed class WorldCatalog
    {
        private readonly Dictionary<string, ItemDefinition> _items;
        private readonly Dictionary<string, QuestDefinition> _quests;

        public WorldCatalog(
            IEnumerable<ItemDefinition> items,
            IEnumerable<QuestDefinition> quests,
            IReadOnlyDictionary<string, IReadOnlyList<string>> npcStock)
        {
            _items = items.ToDictionary(i => i.Id, StringComparer.Ordinal);
            _quests = quests.ToDictionary(q => q.Id, StringComparer.Ordinal);
            NpcStock = npcStock ?? throw new ArgumentNullException(nameof(npcStock));

            foreach (var stock in npcStock)
            {
                foreach (var itemId in stock.Value.Where(id => !_items.ContainsKey(id)))
                {
                    throw new ArgumentException($"NPC '{stock.Key}' stocks unknown item '{itemId}'.", nameof(npcStock));
                }
            }

            foreach (var quest in _quests.Values.Where(q => q.RequiredItemId != null && !_items.ContainsKey(q.RequiredItemId)))
            {
                throw new ArgumentException($"Quest '{quest.Id}' requires unknown item '{quest.RequiredItemId}'.", nameof(quests));
            }
        }

        /// <summary>Sorted by id: anything rendered into a prompt must be deterministic.</summary>
        public IReadOnlyList<ItemDefinition> Items => _items.Values.OrderBy(i => i.Id, StringComparer.Ordinal).ToList();

        public IReadOnlyList<QuestDefinition> Quests => _quests.Values.OrderBy(q => q.Id, StringComparer.Ordinal).ToList();

        /// <summary>Items each NPC starts with, by NPC id.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> NpcStock { get; }

        public bool TryGetItem(string id, out ItemDefinition item) => _items.TryGetValue(id, out item!);

        public bool TryGetQuest(string id, out QuestDefinition quest) => _quests.TryGetValue(id, out quest!);
    }
}
