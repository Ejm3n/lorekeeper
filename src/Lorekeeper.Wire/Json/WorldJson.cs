using System;
using System.Collections.Generic;
using System.Linq;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.World;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Wire.Json
{
    /// <summary>Game content from <c>content/world/world.json</c>: catalog and NPC personas.</summary>
    public sealed class WorldDefinition
    {
        public WorldDefinition(WorldCatalog catalog, IReadOnlyList<NpcPersona> npcs)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Npcs = npcs ?? throw new ArgumentNullException(nameof(npcs));
        }

        public WorldCatalog Catalog { get; }

        public IReadOnlyList<NpcPersona> Npcs { get; }

        public NpcPersona Npc(string npcId) =>
            Npcs.FirstOrDefault(n => string.Equals(n.NpcId, npcId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"No NPC '{npcId}' in world.json.");
    }

    public static class WorldJson
    {
        public static WorldDefinition Parse(string json)
        {
            var root = JObject.Parse(json);
            var items = Array(root, "items").Select(i => new ItemDefinition(
                Str(i, "id"), Str(i, "name"), Str(i, "description")));
            var quests = Array(root, "quests").Select(q => new QuestDefinition(
                Str(q, "id"), Str(q, "title"), Str(q, "summary"), Str(q, "giver"), q.Value<string>("requires_item")));
            var npcs = Array(root, "npcs").ToList();
            var stock = npcs.ToDictionary(
                n => Str(n, "id"),
                n => (IReadOnlyList<string>)Strings(n, "stock"),
                StringComparer.Ordinal);
            var personas = npcs.Select(n => new NpcPersona(
                Str(n, "id"), Str(n, "name"), Str(n, "description"), Str(n, "voice"), Strings(n, "rules"), Str(n, "fallback_line"))).ToList();

            return new WorldDefinition(new WorldCatalog(items, quests, stock), personas);
        }

        private static IEnumerable<JObject> Array(JObject json, string name) =>
            ((JArray?)json[name] ?? throw new FormatException($"Missing '{name}'.")).Cast<JObject>();

        private static string Str(JObject json, string name) =>
            json.Value<string>(name) ?? throw new FormatException($"Missing '{name}' in {json.ToString(Newtonsoft.Json.Formatting.None)}.");

        private static List<string> Strings(JObject json, string name) =>
            ((JArray?)json[name] ?? new JArray()).Select(v => v.Value<string>() ?? string.Empty).ToList();
    }
}
