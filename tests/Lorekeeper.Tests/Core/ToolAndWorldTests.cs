using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;

namespace Lorekeeper.Tests.Core;

public class ToolRegistryTests
{
    private sealed class CountingTool : IGameTool
    {
        public int Calls { get; private set; }

        public ToolSpec Spec { get; } = new(
            "give_item",
            "Give an item.",
            [
                new ToolParameter("item_id", ParameterType.String, "Item id.", allowedValues: ["salt-bread", "lantern-oil"]),
                new ToolParameter("count", ParameterType.Integer, "How many.", required: false),
            ]);

        public ToolOutcome Execute(ToolArguments arguments)
        {
            Calls++;
            return ToolOutcome.Ok("given");
        }
    }

    private static ToolCallBlock Call(string name, params (string Key, object? Value)[] args) =>
        new("call_1", name, new ToolArguments(args.ToDictionary(a => a.Key, a => a.Value)));

    [TestCase("give_item", "item_id", "bell-key", TestName = "value outside the enum")]
    [TestCase("give_item", "count", "two", TestName = "wrong type")]
    [TestCase("give_item", "colour", "red", TestName = "unknown argument")]
    [TestCase("steal_item", "item_id", "salt-bread", TestName = "unknown tool")]
    public void Rejects_invalid_model_output_without_running_the_tool(string tool, string key, string value)
    {
        var counting = new CountingTool();
        var registry = new ToolRegistry([counting]);
        var args = key == "item_id" ? new[] { (key, (object?)value) } : new[] { ("item_id", (object?)"salt-bread"), (key, (object?)value) };

        var outcome = registry.Execute(Call(tool, args));

        Assert.Multiple(() =>
        {
            Assert.That(outcome.IsError, Is.True);
            Assert.That(counting.Calls, Is.Zero);
        });
    }

    [Test]
    public void Rejects_a_missing_required_argument()
    {
        var counting = new CountingTool();

        var outcome = new ToolRegistry([counting]).Execute(Call("give_item", ("count", 1L)));

        Assert.That(outcome.IsError, Is.True);
        Assert.That(outcome.Content, Does.Contain("item_id"));
    }

    [Test]
    public void Runs_a_valid_call()
    {
        var counting = new CountingTool();

        var outcome = new ToolRegistry([counting]).Execute(Call("give_item", ("item_id", "salt-bread"), ("count", 2L)));

        Assert.That(outcome.IsError, Is.False);
        Assert.That(counting.Calls, Is.EqualTo(1));
    }
}

public class InMemoryGameWorldTests
{
    [Test]
    public void An_npc_can_give_each_stocked_item_once()
    {
        var world = new InMemoryGameWorld(TestWorld.Catalog());

        Assert.Multiple(() =>
        {
            Assert.That(world.GiveItem("maren", "salt-bread").Success, Is.True);
            Assert.That(world.GiveItem("maren", "salt-bread").Success, Is.False, "already given");
            Assert.That(world.GiveItem("maren", "ferry-token").Success, Is.False, "not in Maren's stock");
            Assert.That(world.PlayerInventory, Is.EqualTo(new[] { "salt-bread" }));
        });
    }

    [Test]
    public void Quests_check_their_giver_and_prerequisite()
    {
        var world = new InMemoryGameWorld(TestWorld.Catalog());

        Assert.Multiple(() =>
        {
            Assert.That(world.StartQuest("odo", "light-the-causeway").Success, Is.False, "not Odo's quest");
            Assert.That(world.StartQuest("maren", "the-drowned-bell").Success, Is.False, "needs the ferry token");
        });

        var withToken = new InMemoryGameWorld(TestWorld.Catalog(), playerInventory: ["ferry-token"]);
        Assert.That(withToken.StartQuest("maren", "the-drowned-bell").Success, Is.True);
        Assert.That(withToken.StartQuest("maren", "the-drowned-bell").Success, Is.False, "already active");
    }

    [Test]
    public void Npc_tool_enums_list_the_whole_catalog_so_tool_definitions_stay_cacheable()
    {
        var specs = NpcToolset.Create(new InMemoryGameWorld(TestWorld.Catalog()), "maren").Specs;
        var giveItem = specs.Single(s => s.Name == "give_item");

        // Stock changes during play; the tool definitions (part of the cached prefix) must not.
        Assert.That(giveItem.Parameters.Single().AllowedValues, Is.EquivalentTo(new[] { "bell-key", "ferry-token", "lantern-oil", "salt-bread" }));
    }
}
