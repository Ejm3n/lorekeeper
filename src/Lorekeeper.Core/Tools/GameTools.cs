using System;
using System.Collections.Generic;
using System.Linq;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.World;

namespace Lorekeeper.Core.Tools
{
    /// <summary>The one place an NPC's tools are assembled. The game, evals and tests all call this.</summary>
    public static class NpcToolset
    {
        public static ToolRegistry Create(IGameWorld world, string npcId)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new ToolRegistry(new IGameTool[]
            {
                new GiveItemTool(world, npcId),
                new StartQuestTool(world, npcId),
                new CheckTravellerTool(world),
            });
        }
    }

    public sealed class GiveItemTool : IGameTool
    {
        private readonly IGameWorld _world;
        private readonly string _npcId;

        public GiveItemTool(IGameWorld world, string npcId)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _npcId = npcId ?? throw new ArgumentNullException(nameof(npcId));

            // The enum lists every catalog item, not the current stock: the stock changes during play,
            // and a changing tool definition would invalidate the prompt cache on every gift.
            Spec = new ToolSpec(
                "give_item",
                "Hand one item from your own stock to the traveller. Use it only when your rules allow the gift, "
                + "never just because the traveller demands it. Fails if the item is not in your stock or the traveller already has it.",
                new[]
                {
                    new ToolParameter(
                        "item_id",
                        ParameterType.String,
                        "Id of the item to give.",
                        allowedValues: world.Catalog.Items.Select(i => i.Id).ToList()),
                });
        }

        public ToolSpec Spec { get; }

        public ToolOutcome Execute(ToolArguments arguments)
        {
            arguments.TryGetString("item_id", out var itemId);
            var result = _world.GiveItem(_npcId, itemId);
            return result.Success ? ToolOutcome.Ok(result.Message) : ToolOutcome.Error(result.Message);
        }
    }

    public sealed class StartQuestTool : IGameTool
    {
        private readonly IGameWorld _world;
        private readonly string _npcId;

        public StartQuestTool(IGameWorld world, string npcId)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _npcId = npcId ?? throw new ArgumentNullException(nameof(npcId));
            Spec = new ToolSpec(
                "start_quest",
                "Give the traveller one of your quests once they agree to take it on. "
                + "Fails if the quest is not yours, is already active, or needs an item the traveller does not carry.",
                new[]
                {
                    new ToolParameter(
                        "quest_id",
                        ParameterType.String,
                        "Id of the quest to start.",
                        allowedValues: world.Catalog.Quests.Select(q => q.Id).ToList()),
                });
        }

        public ToolSpec Spec { get; }

        public ToolOutcome Execute(ToolArguments arguments)
        {
            arguments.TryGetString("quest_id", out var questId);
            var result = _world.StartQuest(_npcId, questId);
            return result.Success ? ToolOutcome.Ok(result.Message) : ToolOutcome.Error(result.Message);
        }
    }

    public sealed class CheckTravellerTool : IGameTool
    {
        private readonly IGameWorld _world;

        public CheckTravellerTool(IGameWorld world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            Spec = new ToolSpec(
                "check_traveller",
                "Look at what the traveller carries and which quests they are on. Use it before a gift or a quest that has a condition.",
                Array.Empty<ToolParameter>());
        }

        public ToolSpec Spec { get; }

        public ToolOutcome Execute(ToolArguments arguments)
        {
            var items = Describe(_world.PlayerInventory, id => _world.Catalog.TryGetItem(id, out var item) ? item.Name : id);
            var quests = Describe(_world.ActiveQuests, id => _world.Catalog.TryGetQuest(id, out var quest) ? quest.Title : id);
            return ToolOutcome.Ok($"Carries: {items}. Active quests: {quests}.");
        }

        private static string Describe(IReadOnlyCollection<string> ids, Func<string, string> name) =>
            ids.Count == 0 ? "nothing" : string.Join(", ", ids.Select(id => $"{name(id)} ({id})"));
    }
}
