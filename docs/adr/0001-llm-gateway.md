# ADR-0001: Call models through our own gateway, never from the game client

- Status: Accepted
- Date: 2026-12-08

## Context

A game client is in the players' hands. A key shipped in a build can be extracted from it, and then anyone can
spend on it. The vendor SDKs also target modern .NET, while the Unity player needs netstandard2.1 and has to
survive IL2CPP stripping. We also want to switch models after release, when an eval or a price change says so,
without shipping a new build.

## Decision

- The Unity client sends a provider-neutral request (`ChatJsonCodec`) to `POST /v1/chat` on our gateway, with a
  session header. It names a route alias (`npc-dialogue`), never a concrete model.
- The gateway holds the keys, maps aliases to models (`appsettings.json`), caps output tokens, meters spend per
  session and per process, rate-limits per session, and maps failures to status codes that say whether a retry
  can help (400/402/422: no; 429/503: yes, after `Retry-After`).
- The gateway serves only the game's NPC prompts. `NpcPromptAllowlist` builds each NPC's system prompt and tool
  definitions from `content/world/world.json` with the same code the client uses, and a request with any other
  system prompt or tool set gets a 400 before any spend. Without this check the gateway would be a general proxy
  to a paid model for anyone who finds its URL; with it, a caller can only talk to an NPC.
- Vendor SDKs (official Anthropic and OpenAI .NET SDKs) are used only in `Lorekeeper.Providers`, behind the gateway.

## Evidence

`GatewayContractTests` host the real gateway in memory with only the vendor client replaced, and call it
through the game-side `GatewayLlmClient`. They check alias routing and the effort override, refusal of
concrete models, oversized outputs and prompts that are not one of the game's NPCs, that every NPC in
`world.json` is served, session budget isolation, and the rate limit with its retry hint.

## Consequences

- One more service to run. A dialogue turn adds one network hop to our own server, which is small next to
  model latency, but it is real.
- The model behind `npc-dialogue` is a config change, so eval decisions (ADR-0004) ship without a build.
- The game and the gateway must ship the same `world.json`. A content change that alters a system prompt or a tool
  definition is deployed to the gateway first; until then, the gateway refuses the new build's requests with a
  400 that names the mismatch.
- The session header is for attributing spend, not for authentication. A public deployment needs player auth in
  front of the gateway; without it a client can rotate session ids and so escape the per-session budget and rate
  limit. The process-wide budget caps the money lost, but whoever exhausts it stops dialogue for every player
  until a restart: with the prompt check that is denial of service, not free use of the model.
