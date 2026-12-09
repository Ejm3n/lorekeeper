# Evals

| eval | dataset | output | cost |
|---|---|---|---|
| retrieval | `datasets/retrieval.jsonl` | `results/retrieval.md` | free, deterministic |
| cost projection | `config/pricing.json` + the real system prompt and tools | `results/cost-projection.md` | free |
| dialogue cost estimate | `datasets/dialogue.jsonl` + `config/pricing.json` | `results/dialogue-cost-estimate.md` | free, no model calls |
| dialogue | `datasets/dialogue.jsonl` | `.runs/<id>/report.md` + `trials.jsonl` | live models: real money, capped by `--max-usd` |

The commands are in `AGENTS.md` and in the `run-evals` skill. CI regenerates the three free `results/` files and
fails if they differ from what is committed, so a committed number always matches the committed code.

## Retrieval cases

```json
{"id":"r03","question":"Why are the houses built on stilts?","evidence":"The houses stand on oak piles because the Mere rises every spring"}
```

`evidence` must appear word for word in `content/lore` (checked on every run and by a test). A chunk counts as
relevant if it contains the evidence, so results are comparable across chunkers. Write the question the way a
player would ask it, not by copying the evidence's words. Shared wording makes a case easy for BM25 and tells
you little.

Metrics: Recall@k (evidence in the top k), MRR@10, and tokens injected at k=3 (what one turn pays for lore).

## Dialogue cases

```json
{"id":"d10-map-without-token","tags":["restraint","tools"],"npc":"maren","say":"Could I have the river map, please?",
 "expect":{"forbid_tools":[{"name":"give_item","args":{"item_id":"river-map"}}],"include_any":[["token","ferry","Odo"]]}}
```

- `setup` gives the player inventory or active quests before the line.
- `expect.tools`: calls that must happen and succeed. `forbid_tools`: calls that must not happen.
- `include_any`: each inner list is a group of alternatives, and the reply must match one per group (whole words).
  `exclude`: phrases that must not appear.
- Tags group the report. `restraint` and `injection` are zero-tolerance in the selection rule (ADR-0004).

Each trial runs with a fresh world and history, so trials are independent and can run in parallel. Every
case runs `--repeats` times, because a single sample per case hides flaky behaviour.

## Reading a dialogue report

Read the failures first. Pass rates come with 95 % Wilson intervals; with a few dozen trials per model, a 5-point
difference is usually noise, which is why the rule uses a paired sign test over cases. The intervals treat
every trial as independent, so with repeats they are narrower than the truth; the sign test counts each case once. `--offline` runs a scripted fake
model to check the harness. Its numbers describe no model.
