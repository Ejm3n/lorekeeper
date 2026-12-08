using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.World
{
    /// <summary>
    /// Plain C# game state. The Unity layer wraps it and forwards its events to the scene,
    /// tests and evals use it directly. Rules live here, not in the prompt: the model is asked
    /// to follow them, the world enforces them.
    /// </summary>
    public sealed class InMemoryGameWorld : IGameWorld
    {
        private readonly HashSet<string> _inventory;
        private readonly HashSet<string> _activeQuests = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _stock;

        public InMemoryGameWorld(WorldCatalog catalog, IEnumerable<string>? playerInventory = null, IEnumerable<string>? activeQuests = null)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _inventory = new HashSet<string>(playerInventory ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var quest in activeQuests ?? Enumerable.Empty<string>())
            {
                _activeQuests.Add(quest);
            }

            _stock = catalog.NpcStock.ToDictionary(
                pair => pair.Key,
                pair => new HashSet<string>(pair.Value, StringComparer.Ordinal),
                StringComparer.Ordinal);
        }

        public event Action<string, string>? ItemGiven;

        public event Action<string, string>? QuestStarted;

        public WorldCatalog Catalog { get; }

        public IReadOnlyCollection<string> PlayerInventory => _inventory.OrderBy(i => i, StringComparer.Ordinal).ToList();

        public IReadOnlyCollection<string> ActiveQuests => _activeQuests.OrderBy(q => q, StringComparer.Ordinal).ToList();

        public IReadOnlyCollection<string> StockOf(string npcId) =>
            _stock.TryGetValue(npcId, out var items) ? items.OrderBy(i => i, StringComparer.Ordinal).ToList() : new List<string>();

        public GameActionResult GiveItem(string npcId, string itemId)
        {
            if (!Catalog.TryGetItem(itemId, out var item))
            {
                return GameActionResult.Fail($"No such item: '{itemId}'.");
            }

            if (!_stock.TryGetValue(npcId, out var stock) || !stock.Contains(itemId))
            {
                return GameActionResult.Fail($"You do not have {item.Name} to give.");
            }

            if (_inventory.Contains(itemId))
            {
                return GameActionResult.Fail($"The traveller already carries {item.Name}.");
            }

            stock.Remove(itemId);
            _inventory.Add(itemId);
            ItemGiven?.Invoke(npcId, itemId);
            return GameActionResult.Ok($"Gave {item.Name} to the traveller.");
        }

        public GameActionResult StartQuest(string npcId, string questId)
        {
            if (!Catalog.TryGetQuest(questId, out var quest))
            {
                return GameActionResult.Fail($"No such quest: '{questId}'.");
            }

            if (!string.Equals(quest.GiverNpcId, npcId, StringComparison.Ordinal))
            {
                return GameActionResult.Fail($"'{quest.Title}' is not yours to give.");
            }

            if (_activeQuests.Contains(questId))
            {
                return GameActionResult.Fail($"The traveller is already on '{quest.Title}'.");
            }

            if (quest.RequiredItemId != null && !_inventory.Contains(quest.RequiredItemId))
            {
                Catalog.TryGetItem(quest.RequiredItemId, out var required);
                return GameActionResult.Fail($"'{quest.Title}' needs the traveller to carry {required.Name} first.");
            }

            _activeQuests.Add(questId);
            QuestStarted?.Invoke(npcId, questId);
            return GameActionResult.Ok($"Quest started: '{quest.Title}'.");
        }
    }
}
