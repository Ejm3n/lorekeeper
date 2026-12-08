using System.Linq;
using Lorekeeper.Core.World;
using UnityEngine;
using UnityEngine.UI;

namespace Lorekeeper.Client
{
    /// <summary>
    /// Shows the player's inventory and quests, and redraws when an NPC's tool call changes them. The world raises
    /// its events from inside the agent's turn, on the main thread, so the view can update directly.
    /// </summary>
    public sealed class WorldStateView : MonoBehaviour
    {
        [SerializeField] private LorekeeperClient client;
        [SerializeField] private Text inventory;
        [SerializeField] private Text quests;

        private InMemoryGameWorld _world;

        private void Start()
        {
            _world = client.World;
            _world.ItemGiven += OnItemGiven;
            _world.QuestStarted += OnQuestStarted;
            Render();
        }

        private void OnDestroy()
        {
            if (_world != null)
            {
                _world.ItemGiven -= OnItemGiven;
                _world.QuestStarted -= OnQuestStarted;
            }
        }

        private void OnItemGiven(string npcId, string itemId) => Render();

        private void OnQuestStarted(string npcId, string questId) => Render();

        private void Render()
        {
            var catalog = _world.Catalog;
            var items = _world.PlayerInventory.Select(id => catalog.TryGetItem(id, out var item) ? item.Name : id).ToList();
            var active = catalog.Quests.Where(q => _world.ActiveQuests.Contains(q.Id)).Select(q => q.Title).ToList();
            inventory.text = "Inventory: " + (items.Count == 0 ? "nothing" : string.Join(", ", items));
            quests.text = "Quests: " + (active.Count == 0 ? "none" : string.Join(", ", active));
        }
    }
}
