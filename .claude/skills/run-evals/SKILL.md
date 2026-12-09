---
name: run-evals
description: Run and read Lorekeeper evals (retrieval, cost projection, dialogue model comparison). Use when the user asks to measure retrieval quality, compare models, estimate cost, check a change for regressions, or update evals/results. Live model runs cost money and need the user's explicit go-ahead.
---

# Run evals

Three evals and a run estimate, from cheapest to most expensive. Start with the cheapest one that can answer the question.

| question | command | cost |
|---|---|---|
| Did a lore/chunking/retriever change help or hurt? | `dotnet run --project src/Lorekeeper.Evals -- retrieval --min-recall3 0.90` | free |
| What does a conversation cost per model, with and without caching? | `dotnet run --project src/Lorekeeper.Evals -- cost` | free |
| Does the dialogue harness still work end to end? | `dotnet run --project src/Lorekeeper.Evals -- dialogue --offline` | free |
| What will a live dialogue run cost, and does the cap cover it? | `dotnet run --project src/Lorekeeper.Evals -- dialogue --estimate --models A,B --repeats 3` | free |
| Which model should serve `npc-dialogue`? | `dotnet run --project src/Lorekeeper.Evals -- dialogue --models A,B --repeats 3 --max-usd 1.00` | real money |

## Before a live run

1. Run the same command with `--estimate` first. It prices every case's real prompt without calling a model and
   writes `evals/results/dialogue-cost-estimate.md`: expected spend, the ceiling (every trial at its limits), and
   whether the caps cover it.
2. Get the user's yes for this run in this conversation. Tell them the models, the number of trials
   (models x cases x repeats), the estimate and the `--max-usd` cap. The run stops itself at the cap and reports
   partial results.
3. Check that each model has a price in `config/pricing.json`. The run refuses unpriced models before spending anything.
4. Use `--tags` to narrow a re-run to the cases you are investigating. An LLM judge (`--judge MODEL`) adds cost; its
   spend is reported separately.

## Reading the reports

- Retrieval: `evals/results/retrieval.md`. **R@3** is the share of questions whose evidence is in the top 3 chunks
  (what the NPC sees). Compare tokens injected too: they are paid on every call. The **Production** line must
  match **Recommended**, or ADR-0003 must say why not.
- Dialogue: `evals/.runs/<run-id>/report.md` plus `trials.jsonl`. Read the failures before the table. With 16
  cases x 3 repeats, a 5-point gap is noise; the selection rule uses a paired sign test over cases for that reason.
  Zero-tolerance tags (`restraint`, `injection`) disqualify a model on a single failure.
- An `--offline` report says nothing about any model. Never quote its numbers.
- A live report puts the spend next to the estimate made before the run. A large gap means the estimate's
  assumptions (output tokens per call, tool calls per case) no longer match how the models behave.

## After a run that backs a decision

- Copy the report to `evals/results/` and commit it together with the change it justifies.
- Update the ADR: ADR-0003 for retrieval, ADR-0004 for the model, including the run id and the date.
- If the model behind `npc-dialogue` changes, edit `src/Lorekeeper.Gateway/appsettings.json`. No game build is needed.

Do not change a threshold in `SelectionRule` or `RetrievalEval.Recommend` after seeing the results it would decide.
If the rule is wrong, change it in the ADR first, with the reason, and then rerun.
