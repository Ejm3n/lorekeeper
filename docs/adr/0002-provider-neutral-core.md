# ADR-0002: Own a small provider-neutral chat model in Core

- Status: Accepted
- Date: 2026-12-08

## Context

The NPC loop (tool calls, tool results, history, caching hints) has to run inside Unity and be testable without
a network. It also has to work with Anthropic and with OpenAI, whose APIs differ in ways that matter for cost
and correctness:

- caching: explicit breakpoints vs automatic prefix caching;
- token accounting: Anthropic input tokens exclude cached tokens, OpenAI prompt tokens include them;
- reasoning: Anthropic returns signed thinking blocks that must be replayed unchanged, OpenAI's stay server-side;
- tool results: a content block on a user message vs a separate `tool` role message.

## Decision

Core defines its own small model (`ChatRequest`, `ChatResponse`, content blocks, `TokenUsage`, `ToolSpec`) and a
one-method `ILlmClient`. It has no dependencies and builds as netstandard2.1 / C# 9. Vendor differences are
handled in mappers in `Lorekeeper.Providers`:

- Cache intent is a `CachePolicy` on the request; each mapper turns it into that vendor's mechanism.
- Usage is normalized to *uncached input / cache read / cache write / output*, the four things that are priced.
- Vendor-specific blocks that must round-trip (signed thinking) travel as `OpaqueBlock(provider, type, fields)`.
  They are replayed to the provider that produced them and dropped for the others.

Retries, metering and routing are decorators over `ILlmClient`, so each is written and tested once.

## Alternatives considered

- **Microsoft.Extensions.AI `IChatClient`** is the standard .NET abstraction. It was not used for Core because it
  would bring its package graph into the Unity player, where we would own version conflicts and IL2CPP
  stripping issues, and because the four differences above would still need to be modelled explicitly. The
  gateway could expose an `IChatClient` adapter later if other services need one.
- **Calling one vendor's SDK directly in game code.** Ruled out by ADR-0001, and it would tie the dialogue loop
  to one vendor's message shapes.

## Consequences

- About ten small types to maintain. Each mapper is covered by tests built from real response JSON, deserialized
  by the SDK itself.
- A new provider is a new mapper plus a price entry, with no change to Core or the game.
