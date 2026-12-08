using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Wire.Json;
using Newtonsoft.Json;

namespace Lorekeeper.Evals.Cost;

/// <summary>
/// Token sizes of the prompt parts the game really sends, built by the same code that builds them in play.
/// Cost estimates start here, so they price the actual prompt, not a guess at its length.
/// </summary>
public sealed class PromptFootprint
{
    private readonly WorldDefinition _world;
    private readonly ITokenEstimator _tokens;

    public PromptFootprint(WorldDefinition world, ITokenEstimator tokens)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
    }

    public int SystemTokens(string npcId) =>
        _tokens.Estimate(new PromptBuilder(_world.Catalog).BuildSystemPrompt(_world.Npc(npcId)));

    /// <summary>The NPC's tool definitions as the gateway sends them.</summary>
    public int ToolTokens(string npcId)
    {
        var tools = NpcToolset.Create(new InMemoryGameWorld(_world.Catalog), npcId).Specs;
        var request = new ChatRequest("x", string.Empty, [ChatMessage.User("x")], tools, 1);
        return _tokens.Estimate(ChatJsonCodec.EncodeRequest(request)["tools"]!.ToString(Formatting.None));
    }

    /// <summary>System prompt plus tool definitions: identical on every call of an NPC, so it is the cacheable prefix.</summary>
    public int StablePrefixTokens(string npcId) => SystemTokens(npcId) + ToolTokens(npcId);

    public int Tokens(string text) => _tokens.Estimate(text);
}
