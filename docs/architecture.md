# Architecture

## One NPC turn

```mermaid
sequenceDiagram
    participant P as Player
    participant A as NpcAgent (Unity)
    participant R as LoreIndex
    participant G as Gateway
    participant V as Vendor API
    participant W as IGameWorld
    P->>A: "I'm starving"
    A->>R: search(top 3)
    A->>A: history.Append(user turn: lore + escaped player text)
    loop up to MaxToolRounds + 1 calls
        A->>G: ChatRequest(alias, system, window, tools, tool_choice)
        G->>G: alias → model, NPC prompt check, output cap, budgets
        G->>V: SDK call (cache breakpoints / automatic cache)
        V-->>G: content + usage
        G-->>A: ChatResponse (neutral JSON)
        alt tool calls
            A->>W: validated calls (give_item, start_quest, ...)
            W-->>A: Ok / Fail("needs the ferry token")
            A->>A: history.Append(all tool results in one message)
        else text
            A-->>P: NPC line
        end
    end
```

- The loop is bounded. The last allowed call sends `tool_choice: none`, so the model has to answer in words. If it
  still emits tool calls, they are answered (to keep the transcript valid) and the player hears the persona's
  fallback line.
- A refusal or an empty answer becomes the persona's fallback line, so the player never sees a raw error.
- One turn at a time per NPC: a second `RespondAsync` while one is running throws instead of interleaving
  two tool loops in one history.

## Layers

| layer | rule |
|---|---|
| Core | No dependencies, netstandard2.1, C# 9. Runs in the Unity player and on the server. Knows nothing about vendors or HTTP. |
| Wire | The JSON contract (`ChatJsonCodec`) and the game-side `GatewayLlmClient`. Newtonsoft, because Unity ships it and it is IL2CPP-safe with explicit converters. |
| Providers | The only code that touches vendor SDKs. Maps the neutral model to each SDK and back. |
| Gateway | Holds the keys. Applies routing, budgets, the output cap and rate limits. |
| Evals, MCP | Tools for developers and agents. They use the same `LoreIndex`, `MeteredLlmClient` and price table as production, so the numbers describe the shipped code. |

`ILlmClient` is one method, so cross-cutting concerns are decorators: `RetryingLlmClient` (full-jitter backoff,
honours `Retry-After`), `MeteredLlmClient` (prices each call, enforces a budget before the next one) and
`RoutingLlmClient` (alias → model → provider).

## Prompt cache invariants

The bill depends on these, so they are tested:

1. **The system prompt is byte-stable.** It holds no time, no random order, and no current stock; catalog lists are
   sorted. Volatile facts belong in tool results (`check_traveller`) or the user turn.
2. **The tool definitions are byte-stable.** Tools are sorted by name, and enums list the whole catalog, not what
   an NPC has right now.
3. **History is append-only, except trimming at the front in whole exchanges.** Trimming goes down to 60 % of
   the window, not just under the limit, so the next several turns reuse the same prefix instead of shifting
   it every turn.
4. **A trim also drops the reasoning it invalidated.** A signed thinking block is bound to everything sent before
   it, so removing earlier exchanges invalidates every thinking block still in the window, and models that check
   the binding (Anthropic's 5.x models, Haiku 5.5 included) reject the request with a 400. Removing a leading run
   of thinking blocks, or all of them, is allowed. So when the window start moves, `ConversationHistory` leaves
   out the reasoning of every message appended before the move and keeps the reasoning produced after it. The
   trim has already cost a cache miss, so this costs nothing more.
5. **Lore stays in the turn it was retrieved for.** Stripping it from old turns would save tokens but would
   rewrite the middle of the history, which breaks the cache and every later thinking block.

## Failure handling

| failure | where | behaviour |
|---|---|---|
| vendor 429 / 5xx / overload | Providers → Gateway | The SDK retries, then the gateway returns 503 with `Retry-After`. The client's `RetryingLlmClient` backs off. |
| provider rejects the request | Gateway | 422 `upstream_error`. Not retried, since the same request would fail again. |
| unknown alias, output cap exceeded, bad JSON, a system prompt or tool set that is not one of the game's NPCs | Gateway | 400 `bad_request` before any spend. |
| session or process budget reached | Gateway | 402 `budget_exceeded`. Never retried. |
| client over its rate | Gateway | 429 `rate_limited` with `Retry-After`. |
| invalid tool call from the model | Core | The tool does not run. The error goes back to the model as an `is_error` result so it can correct itself. |
| route without a key or a price | Gateway startup | The process refuses to start. |

## Trust boundaries

- **Keys** exist only in the gateway's environment. The Unity build contains none.
- **Prompts** the gateway pays for are the game's own: the system prompt and tool definitions of a request must be
  one NPC's, as `NpcPromptAllowlist` builds them from `world.json`. The messages are still the client's, as a
  player's words have to be.
- **Model output** is input. Tool arguments are checked against the schema (types, required fields, enums,
  unknown keys), and game rules are enforced by `IGameWorld`, not by the prompt.
- **Player text** is escaped (`<` and `>`) and wrapped in `<player>` so it cannot close or open the prompt's own
  sections. The `injection` eval cases test this, and one failure disqualifies a model.
- **The session id** attributes spend and rate. It is not authentication. A public deployment puts player
  auth in front of the gateway.
