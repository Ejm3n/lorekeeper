using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Wire.Json;
using Newtonsoft.Json;

namespace Lorekeeper.Gateway;

/// <summary>
/// The prompts this gateway serves: for each NPC in the game's world, the system prompt and tool definitions the
/// game builds for it, with the same <see cref="PromptBuilder"/> and <see cref="NpcToolset"/> calls the client makes.
/// A request with any other system prompt or tool set is refused before it costs anything, so the keys behind the
/// gateway buy NPC dialogue and not general use of the model. The game and the gateway must ship the same content.
/// </summary>
public sealed class NpcPromptAllowlist
{
    private readonly Dictionary<string, NpcPrompt> _bySystemPrompt = new(StringComparer.Ordinal);

    public NpcPromptAllowlist(WorldDefinition world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.Npcs.Count == 0)
        {
            throw new InvalidOperationException("world.json has no NPCs, so the gateway would refuse every request.");
        }

        var prompts = new PromptBuilder(world.Catalog);

        // Tool definitions list the whole catalog, never live state, so a fresh world yields the game's exact specs.
        var specWorld = new InMemoryGameWorld(world.Catalog);
        foreach (var npc in world.Npcs)
        {
            var systemPrompt = prompts.BuildSystemPrompt(npc);
            if (!_bySystemPrompt.TryAdd(systemPrompt, new NpcPrompt(npc.NpcId, Canonical(NpcToolset.Create(specWorld, npc.NpcId).Specs))))
            {
                throw new InvalidOperationException($"NPC '{npc.NpcId}' has the same system prompt as another NPC.");
            }
        }
    }

    /// <summary>Null when the request carries one NPC's system prompt with that NPC's tools; otherwise the reason it does not.</summary>
    public string? Refusal(ChatRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_bySystemPrompt.TryGetValue(request.SystemPrompt, out var npc))
        {
            return "The system prompt is not one of this game's NPC prompts (client and gateway content may differ).";
        }

        return Canonical(request.Tools) == npc.Tools
            ? null
            : $"The tool definitions are not the ones NPC '{npc.NpcId}' uses (client and gateway content may differ).";
    }

    private static string Canonical(IReadOnlyList<ToolSpec> tools) => ChatJsonCodec.EncodeTools(tools).ToString(Formatting.None);

    private sealed record NpcPrompt(string NpcId, string Tools);
}
