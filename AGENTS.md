# Lorekeeper: agent guide

Lorekeeper is LLM-driven NPC dialogue for a Unity game: tool use for game actions, RAG over the game's lore,
cost metering, and evals that pick a model by quality and price. Read this file before changing anything.
`README.md` explains the design, and `docs/adr/` explains why it is built this way.

## Commands

```sh
dotnet build Lorekeeper.sln                                          # warnings are errors
dotnet test tests/Lorekeeper.Tests                                   # no keys, no network
dotnet run --project src/Lorekeeper.Evals -- retrieval --min-recall3 0.90   # free, deterministic
dotnet run --project src/Lorekeeper.Evals -- cost                    # free
dotnet run --project src/Lorekeeper.Evals -- dialogue --offline      # free: tests the harness, not a model
dotnet run --project src/Lorekeeper.Evals -- dialogue --estimate --models A,B   # free: prices a live run
```

A live eval (`dialogue --models ...`) **costs money**. Run it only when the user asks you to in this conversation,
always with `--max-usd`, and tell them the cap before you start. A live eval never runs on its own initiative.

## Projects and what they may depend on

| project | target | may reference | role |
|---|---|---|---|
| `Lorekeeper.Core` | netstandard2.1, C# 9 | nothing | domain: chat model, agent loop, tools, RAG, cost |
| `Lorekeeper.Wire` | netstandard2.1, C# 9 | Core, Newtonsoft.Json | JSON contract, gateway client, content loaders |
| `Lorekeeper.Providers` | net9.0 | Core, Anthropic and OpenAI SDKs | vendor adapters, alias routing |
| `Lorekeeper.Gateway` | net9.0 | Wire, Providers | keys, routing, budgets, rate limits |
| `Lorekeeper.Evals` | net9.0 | Wire, Providers | retrieval, dialogue and cost evals |
| `Lorekeeper.Mcp` | net9.0 | Wire, MCP SDK | tools for coding agents |

Core and Wire are copied into the Unity package as DLLs, so they stay on netstandard2.1 and C# 9
(`build/UnityPlugin.props`): no records, no `init`, no file-scoped namespaces, no package references in Core.
Vendor SDKs and API keys live only on the gateway.

## Rules that are easy to break

- **Every model call is metered.** Calls go through `MeteredLlmClient`; a model with no entry in
  `config/pricing.json` fails instead of being treated as free.
- **The prompt prefix is stable.** The system prompt and tool definitions must be byte-identical across calls
  (no timestamps, nothing in hash order, tool enums list the whole catalog). History is trimmed only at the
  front and only in whole exchanges, which keeps the prompt cache warm. A signed thinking block is bound to
  everything sent before it, so a trim invalidates the blocks still in the window; `ConversationHistory` leaves
  them out after a trim. Never edit, reorder or remove a message in the middle of the history.
- **Model output is untrusted.** Tool calls are validated against their schema before they run, the world
  enforces its own rules, and player text is escaped before it goes into the prompt.
- **Decide by numbers.** A retrieval change reruns the retrieval eval and updates `evals/results/retrieval.md`
  and ADR-0003. A model change needs a live eval and an update to ADR-0004. Do not change a threshold in a
  decision rule after you have seen the results it would decide.
- **One composition root per process.** The gateway wires services in `GatewayServices`, the evals in
  `Program.cs`, and production retrieval is built only by `LoreIndex`. Do not add a second construction path.

## Unity

The client is the UPM package `unity/com.lorekeeper.client`; the demo project `unity/LorekeeperDemo` adds it by
path. The package holds adapters only. Logic goes in Core or Wire, where the tests and evals can reach it. The
`unity-setup` skill has the steps.

- Never edit Unity-serialized files by hand: `.unity`, `.prefab`, `.asset`, `.meta`, `.mat`, `.controller`,
  `ProjectSettings/*`, `Packages/manifest.json` and the rest. A hook blocks file edits to them.
- All Unity work (objects, components, serialized fields, packages, scenes) goes through the Unity MCP server.
- If the Unity MCP server is not connected, stop. Say that Unity is not running and what is blocked. Do not
  work around it, and do not prepare files "for later". Check compilation in the editor, not against old DLLs.

## Git

Work on `dev` or a feature branch, never on `main`. Make small single-purpose commits and stage files by name.
Never amend, rebase, force-push, or push without being asked.
