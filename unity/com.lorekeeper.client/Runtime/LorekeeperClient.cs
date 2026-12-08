using System;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Rag;
using Lorekeeper.Core.Resilience;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Wire.Http;
using Lorekeeper.Wire.Json;
using UnityEngine;

namespace Lorekeeper.Client
{
    /// <summary>
    /// The game's one composition root for Lorekeeper. It builds the gateway client, the lore index and the world
    /// once, in <c>Awake</c>, and hands each NPC its agent. Nothing else in the game constructs Core objects, so
    /// views ask for their agent in <c>Start</c>.
    /// </summary>
    public sealed class LorekeeperClient : MonoBehaviour
    {
        [Tooltip("Base URL of the Lorekeeper gateway. Keys and model choice live there, never in the game.")]
        [SerializeField] private string gatewayUrl = "http://localhost:5000/";

        [Tooltip("Gateway route alias. The gateway maps it to a model (ADR-0004), so switching models needs no game build.")]
        [SerializeField] private string modelAlias = "npc-dialogue";

        [SerializeField, Min(1)] private int requestTimeoutSeconds = 30;

        [Tooltip("History window per NPC, in estimated tokens. Trimmed from the front in whole exchanges.")]
        [SerializeField, Min(1000)] private int historyTokens = 6000;

        private WorldDefinition _content;
        private IRetriever _lore;
        private PromptBuilder _prompts;
        private ILlmClient _llm;

        /// <summary>The game state tool calls act on. Views subscribe to its events.</summary>
        public InMemoryGameWorld World { get; private set; }

        public NpcAgent CreateAgent(string npcId)
        {
            if (_llm == null)
            {
                throw new InvalidOperationException(nameof(LorekeeperClient) + " is not initialised yet: ask for agents in Start, not Awake.");
            }

            return new NpcAgent(
                _content.Npc(npcId),
                _llm,
                _lore,
                NpcToolset.Create(World, npcId),
                _prompts,
                new ConversationHistory(HeuristicTokenEstimator.Instance, historyTokens),
                new NpcAgentOptions(modelAlias));
        }

        private void Awake()
        {
            _content = ResourcesContent.LoadWorld();
            _lore = LoreIndex.Build(ResourcesContent.LoadLore());
            _prompts = new PromptBuilder(_content.Catalog);
            World = new InMemoryGameWorld(_content.Catalog);

            // The session id only attributes spend on the gateway; it is not an identity and carries nothing personal.
            var gateway = new GatewayLlmClient(new UnityWebRequestTransport(requestTimeoutSeconds), new Uri(gatewayUrl), Guid.NewGuid().ToString("N"));
            _llm = new RetryingLlmClient(gateway, RetryPolicy.Default);
        }
    }
}
