---
name: update-pricing
description: Update config/pricing.json with current per-token prices for Anthropic and OpenAI models, including cache read/write and long-context tiers. Use when prices change, a model is added or retired, or a cost number looks stale.
---

# Update model prices

`config/pricing.json` is the only place prices live. The gateway's budgets, the evals and the MCP
`estimate_cost` tool all read it, and a model missing from it is refused rather than treated as free.

1. Read the vendors' official pricing pages, not memory or third-party summaries:
   - Anthropic: the pricing page in the Claude docs (base input, output, cache write with 5-minute TTL, cache read).
   - OpenAI: the API pricing page (input, cached input, output; long-context rates where they are listed).
2. For each model, fill `standard` and, if the vendor charges more above a prompt size, `long_context` with
   `above_prompt_tokens`. Prices are USD per million tokens.
3. If a vendor does not publish a rate (for example a cache-write price for automatic caching), write how you
   derived it in the model's `note`, and keep it consistent with how the vendor bills (OpenAI: no write premium).
4. Set `as_of` to today's date and list the pages you used in `source`.
5. Run `dotnet test` (the price table and calculator tests) and
   `dotnet run --project src/Lorekeeper.Evals -- cost`, then commit `config/pricing.json` together with the
   regenerated `evals/results/cost-projection.md`.
6. If the cheapest qualifying model changed, say so: ADR-0004's decision may need a rerun.
