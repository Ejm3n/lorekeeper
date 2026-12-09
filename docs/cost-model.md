# What an NPC line costs

## Where the tokens go

A model call is billed per token, at different rates for different kinds of token:

| kind | typical rate vs base input | what it is here |
|---|---|---|
| uncached input | 1× | the new part of the prompt: this turn's player line and lore |
| cache write | 1.25× (Anthropic, 5-minute TTL); 1× (OpenAI) | the first time a prefix is seen |
| cache read | 0.05–0.1× | system prompt, tool definitions, earlier turns |
| output | 5× | the NPC's line, tool-call arguments, and reasoning tokens |
| long context | higher input and output rates, per model in `config/pricing.json` | only above a vendor threshold (100k–272k prompt tokens), which a 6k-token window never reaches |

Reasoning ("thinking") tokens are billed as output. NPC turns run at low effort because a line of dialogue does
not need long deliberation, and output is the most expensive kind of token.

## Why conversation cost grows faster than its length

Every call resends the whole prompt: system + tools + history + this turn. Without a cache, a conversation of
*n* lines costs O(n²) input tokens, because line *k* pays for all *k − 1* lines before it. With a cache, the
repeated prefix is read at 5–10 % of the price, and cost grows close to linearly. Tool use doubles the calls on
the lines that use a tool, and the second call re-reads everything the first one did.

The design keeps that prefix cacheable (see `docs/architecture.md`, "Prompt cache invariants"):

- The stable prefix (system prompt + tool definitions), an estimated 829 tokens, is identical for every
  conversation with the same NPC, so under steady traffic it is read from cache even on the first line. This
  holds on Anthropic, whose minimum cacheable prompt for current models is 512 tokens. On OpenAI the automatic
  cache needs 1,024 tokens, so the prefix is not shared between conversations, though history still caches
  within one. The 829 is ~4 characters per token; an error of 25 % would cross 1,024, so it is the first number
  to check against the `cache_read` tokens of a live run.
- History is append-only, and trimming happens in large steps (down to 60 % of the window), so most lines reuse
  the previous prefix.

## Numbers

`dotnet run --project src/Lorekeeper.Evals -- cost` prices a 12-line conversation call by call with each vendor's
caching rules. Tokens are estimated at ~4 characters per token; prices are from `config/pricing.json`
(2026-12-08).

| model | no cache | with cache | saved | per 1,000 lines |
|---|---:|---:|---:|---:|
| claude-haiku-5-5 | $0.0057 | $0.0018 | 69 % | $0.15 |
| gpt-6-luna | $0.0057 | $0.0018 | 68 % | $0.15 |
| gpt-6.1-terra | $0.0566 | $0.0157 | 72 % | $1.31 |
| claude-sonnet-5-5 | $0.1131 | $0.0306 | 73 % | $2.55 |
| gpt-6.2-sol | $0.1131 | $0.0315 | 72 % | $2.62 |
| claude-opus-5-5 | $0.2262 | $0.0611 | 73 % | $5.09 |

What follows from the table:

- **Model choice matters about ten times more than caching does.** Caching is worth 3–4×. The gap between the
  smallest and the largest model is ~35×. So the dialogue eval asks whether a small model is good enough,
  and the decision rule takes the cheapest model that is not measurably worse.
- **Padding the prefix to 1,024 tokens for OpenAI's cross-conversation cache is not worth it.** Each new
  conversation would read the prefix from cache instead of paying full price once. But the ~200 filler tokens
  are then read on every call, and the net saving is a few percent, paid for with filler text in the prompt.
- **Retrieval depth is a cost lever.** Three ~75-token chunks add ~220 tokens per line, and they stay in history.
  The retrieval eval reports tokens injected next to recall for this reason. The 240-token window config injects
  570 tokens per line at k=3, 2.6× the production config, and still has a lower Recall@3.

## Where the meter runs

- `MeteredLlmClient` prices each response by the model that actually served it, including snapshot ids such as
  `claude-haiku-5-5-20261001`, and records it in a `CostLedger`.
- The gateway stacks two meters: a per-session budget and a process-wide kill switch. Both check before the
  call, so a session can overshoot its cap by the calls already in flight when it is reached: one, for a client
  that waits for each answer, as `NpcAgent` does per NPC.
- Eval runs share one budget across all trials (`--max-usd`) and stop with a partial report when it is reached.
  `dialogue --estimate` prices a run before it starts, from the same prompts the run will send, and says whether
  the cap covers the expected spend and the ceiling (`evals/results/dialogue-cost-estimate.md`).
- A model with no price is an error everywhere. An unpriced call would otherwise be invisible spend.
