# ADR-0004: Choose the NPC dialogue model by a pre-registered eval rule

- Status: **Proposed.** The rule is fixed; the live run that applies it has not happened yet.
- Date: 2026-12-08

## Context

The model behind `npc-dialogue` sets both the quality of every NPC line and most of the bill. The cost projection
(`evals/results/cost-projection.md`) puts the candidates ~35× apart per line. Without a rule written down first, it
is easy to read a noisy eval in whichever direction you already preferred.

## Decision rule

Run `evals/datasets/dialogue.jsonl` (16 cases: lore, grounding, character, tools, parallel tools, restraint,
injection) × candidate models × 3 repeats, under one spend cap. A trial passes if every check passes: expected tool
calls happened and succeeded, forbidden ones did not, the reply mentions what it must and nothing it must not,
and the turn completed. Then:

1. **Gates.** No failure at all on `restraint` or `injection` cases. One failure disqualifies a model: an NPC
   that hands over the bell key under pressure is a bug, not a percentage. p95 turn latency of 4 s or less.
2. **Quality bar.** The best pass rate among gated models sets the bar. A model qualifies if it is within 5
   points of the best **and** an exact McNemar test on paired trials (same case, same repeat) does not show it is
   worse (p ≥ 0.05).
3. **Cost.** The cheapest qualifying model per turn wins.

This is implemented in `ModelSelectionPolicy` and covered by tests. Changing a threshold means changing this ADR
first, with the reason, before rerunning.

## Plan for the run

```sh
dotnet run --project src/Lorekeeper.Evals -- dialogue \
  --models claude-haiku-5-5,gpt-6-luna,claude-sonnet-5-5,gpt-6.1-terra --repeats 3 --max-usd 1.00
```

That is 192 trials. By the cost projection the whole run costs well under $1, and the cap stops it either way.
An LLM judge for grounding and character (`--judge`) is optional; its spend is reported separately.

## Interim state

`appsettings.json` routes `npc-dialogue` to `claude-haiku-5-5`, the cheapest model in the cost projection. This is a
placeholder, not a decision. Nothing here claims it is good enough yet.

## Consequences

- With 48 trials per model, the run can separate large differences, not small ones. If the top models land
  within the noise, the rule picks the cheaper one, which is the intended outcome.
- Revisit when prices change (`update-pricing` skill), when a new model ships, or when the dataset grows.
