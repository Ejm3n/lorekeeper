# Lorekeeper

NPCs for a Unity game that talk through an LLM and act in the world through tool calls. Answers are grounded in
the game's lore by retrieval, every token is priced, and the model is chosen by a decision rule written before
the eval that applies it.

The point of the repository is the engineering around the model: a provider-neutral core that runs inside Unity,
a gateway that keeps keys and spend off the client, evals that produce numbers you can act on, and a codebase
set up for working with coding agents.

```mermaid
flowchart LR
    subgraph Unity["Unity client (Core + Wire DLLs)"]
        NPC[NpcAgent<br/>tool loop] --> RAG[LoreIndex<br/>BM25 over lore]
        NPC --> Tools[ToolRegistry<br/>validates model calls]
        Tools --> World[IGameWorld<br/>enforces rules]
        NPC --> GW[GatewayLlmClient]
    end
    GW -- "POST /v1/chat<br/>neutral JSON + session id" --> Gateway
    subgraph Gateway["Gateway (ASP.NET)"]
        Limits[rate limit<br/>session + process budgets] --> Router[alias routing<br/>npc-dialogue → model]
        Router --> A[Anthropic SDK]
        Router --> O[OpenAI SDK]
    end
    Evals[Evals CLI] --> Router
    MCP[MCP server] --> RAG
```

## Quick start

Requires the .NET 9 SDK. Nothing below needs an API key.

```sh
dotnet build Lorekeeper.sln
dotnet test tests/Lorekeeper.Tests                                        # 80 tests
dotnet run --project src/Lorekeeper.Evals -- retrieval --min-recall3 0.90  # retrieval quality, CI gate
dotnet run --project src/Lorekeeper.Evals -- cost                          # cost per conversation by model
dotnet run --project src/Lorekeeper.Evals -- dialogue --offline            # dialogue eval harness, fake model
dotnet run --project src/Lorekeeper.Evals -- dialogue --estimate --models claude-haiku-5-5,gpt-6-luna   # what a live run would cost
```

With keys in the environment (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`):

```sh
dotnet run --project src/Lorekeeper.Evals -- dialogue --models claude-haiku-5-5,gpt-6-luna --repeats 3 --max-usd 1.00
dotnet run --project src/Lorekeeper.Gateway                                # refuses to start without the keys its routes need
```

## What is where

| area | look at | what to notice |
|---|---|---|
| Anthropic and OpenAI APIs | `src/Lorekeeper.Providers` | Both official SDKs behind one interface. Cache breakpoints on system and last message (Anthropic) vs automatic prefix caching (OpenAI). OpenAI's `prompt_tokens` includes cached tokens and Anthropic's `input_tokens` does not, so both are normalized. Signed thinking blocks are replayed to the same provider. |
| Tool use | `Core/Dialogue/NpcAgent.cs`, `Core/Tools` | Bounded loop with `tool_choice: none` on the last round. Parallel calls are answered in one message. Arguments are validated against the schema because model output is untrusted. Errors go back to the model as `is_error` results. The world enforces rules the prompt only describes. |
| RAG | `Core/Rag` | BM25 inverted index, a feature-hashing embedder, exact cosine search, reciprocal rank fusion and a top-k heap, written from scratch. Production uses BM25 because the eval said so (below). |
| Token cost | `Core/Cost`, `docs/cost-model.md` | Per-call pricing with cache read/write and long-context tiers. Budgets are enforced before the call. A stable prompt prefix keeps the cache warm, and history is trimmed with hysteresis so the cache survives trimming. |
| Measuring | `src/Lorekeeper.Evals`, `evals/` | Retrieval: Recall@k and MRR over a chunker × retriever grid. Dialogue: models × cases × repeats under a spend cap, Wilson intervals, a paired sign test over cases, and a selection rule written before the data. Every live run is priced first from its real prompts. |
| Decisions | `docs/adr/` | Each decision cites the numbers it rests on and the command that reproduces them. |
| Agents | `AGENTS.md`, `.claude/`, `.mcp.json`, `src/Lorekeeper.Mcp` | Repo rules for any agent. Skills for recurring workflows. Review, eval-analysis and lore subagents. A hook that blocks hand edits to Unity YAML. An MCP server that gives agents the NPCs' own retriever and price table. |
| Unity client | `unity/com.lorekeeper.client`, `unity/LorekeeperDemo` | Adapters only: a UnityWebRequest transport, one composition root, uGUI views. The game runs the same `NpcAgent`, retriever and lore files the evals measure, and holds no keys. |
| Service design | `src/Lorekeeper.Gateway` | Keys never reach the client. The gateway pays only for the game's own NPC prompts, so it is not an open proxy to the model. Per-session and per-process budgets, rate limiting, and status codes that tell the client whether to retry. Startup fails on a route without a key or a price. |

## Results so far

**Retrieval** (`evals/results/retrieval.md`, deterministic, 36 questions over 7 lore files):

| config | R@1 | R@3 | MRR@10 | tokens injected per turn |
|---|---:|---:|---:|---:|
| heading chunks + BM25 (production) | 67 % | **97 %** | 0.819 | **220** |
| heading chunks + hybrid (BM25 + hashing vectors, RRF) | 69 % | 94 % | 0.815 | 234 |
| heading chunks + hashing vectors | 61 % | 78 % | 0.722 | 232 |
| 240-token windows + BM25 | 78 % | 94 % | 0.872 | 570 |

The hybrid lost. A hashing embedder is still lexical, so fusing it with BM25 adds noise without adding meaning.
The one question the production config misses ("why are the houses built on **stilts**?" against lore that says
"oak **piles**") is the kind a semantic embedding model would fix. That is the next experiment, and the
`IEmbedder` seam is there for it (ADR-0003).

**Cost** (`evals/results/cost-projection.md`, 12-line conversation, estimated tokens): caching cuts the bill by
68–73 % on every model. The cheapest models cost about $0.15 per 1,000 player lines. The stable prefix is an
estimated 829 tokens, under OpenAI's 1,024-token caching minimum, so on OpenAI it is not shared between
conversations. The estimate is ~4 characters per token, and an error of 25 % would cross that minimum, so the
first live run's cache-read tokens are what settle it.

**Dialogue model** (ADR-0004): `npc-dialogue` routes to claude-haiku-5-5 provisionally. It is the cheapest
candidate, so the rule picks it if it qualifies, but no live run has applied the rule yet. The rule decides every
change to that route: gates first (zero tolerance on restraint and injection), then a quality bar with a paired
sign test over cases, then price. The run that applies it (4 models × 16 cases × 3 repeats) is priced from its
real prompts before it runs (`evals/results/dialogue-cost-estimate.md`): $0.20 expected, $5.07 if every trial
hit the agent's limits, so the $1.00 cap bounds the worst case. An Opus judge would add $0.58, nearly 3× the
run, which is why the judge is opt-in. The offline run checks the harness: its scripted fake fails 11 of 16
cases, which shows the scorers do catch failures.

## Unity client

`unity/com.lorekeeper.client` is a UPM package. `unity/LorekeeperDemo` is a Unity 6000.3 project that adds it by
path and holds the demo scene, `Assets/Scenes/Lorekeeper.unity`. The DLLs and content the package runs on are
build output, so build once before you open the project:

```sh
dotnet build Lorekeeper.sln -c Release -p:SyncUnityPlugins=true   # Core + Wire DLLs and content/ into the package
```

- `LorekeeperClient` is the one composition root. It builds the gateway client with retries, the lore index over
  the same files the retrieval eval scored, and the world, and it hands each NPC its `NpcAgent`.
- `UnityWebRequestTransport` implements Wire's `IHttpTransport`. Core never leaves Unity's main thread (no
  `ConfigureAwait(false)`), so requests are created where Unity requires them.
- `NpcDialogueView` and `WorldStateView` are uGUI views. A tool call that changes the world raises an event, and
  the inventory redraws.

Checked in Unity 6000.3: it compiles with no warnings. In Play mode with the gateway stopped, the NPC answers
with its fallback line after the retries. Against a local stub of the gateway protocol, a tool call hands over
the item and the inventory updates. The scene is built through the Unity MCP server (`unity-setup` skill).

## Not done

- **.NET 10.** The server-side projects target net9.0, the SDK on the machine this was built on. Moving them to
  the current LTS is a one-line change in `Directory.Build.props` and `global.json`.
- **The live dialogue eval.** It is priced at $0.20 expected under a $1.00 cap
  (`evals/results/dialogue-cost-estimate.md`) and has not been run. Until it is, the model choice rests on price,
  and every cost figure here on estimated tokens rather than the usage a provider reports.
- **Player authentication.** The session header attributes spend; it is not a security boundary. A client that
  rotates session ids escapes the per-session budget and rate limit, and can exhaust the process budget, which
  stops dialogue for every player (ADR-0001). The gateway does refuse anything but the game's NPC prompts, so
  this is denial of service, not free use of the model.
