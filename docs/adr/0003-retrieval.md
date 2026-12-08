# ADR-0003: Retrieve lore with heading-aware chunks and BM25

- Status: Accepted
- Date: 2026-12-08

## Context

NPCs must answer from the game's lore and not invent it. Every lore token goes into a prompt, and it stays
in the conversation history, so retrieval quality and retrieval size both matter. The lore is short Markdown:
7 files, about 30 sections of one or two paragraphs each.

## Decision rule (written before the results)

Score each chunker × retriever config on `evals/datasets/retrieval.jsonl` (36 questions, each with an evidence
sentence quoted from the lore). A chunk is relevant if it contains the evidence, so the score does not depend on
how a config cuts the text.

1. Take the best Recall@3. The NPC sees the top 3 chunks.
2. Among configs within one question of it, choose the one that injects the fewest tokens per turn.
3. Break remaining ties by MRR@10.

## Evidence

`dotnet run --project src/Lorekeeper.Evals -- retrieval` (deterministic; full table in
`evals/results/retrieval.md`):

| config | R@1 | R@3 | R@5 | MRR@10 | tokens / turn |
|---|---:|---:|---:|---:|---:|
| **heading-64 + BM25** | 67 % | **97 %** | 97 % | 0.819 | **220** |
| heading-160 + BM25 | 69 % | 97 % | 97 % | 0.829 | 225 |
| heading-64 + hybrid (BM25 + hashing-512, RRF k=60) | 69 % | 94 % | 94 % | 0.815 | 234 |
| heading-64 + hashing-512 | 61 % | 78 % | 86 % | 0.722 | 232 |
| window-240/60 + BM25 | 78 % | 94 % | 100 % | 0.872 | 570 |
| window-60/15 + BM25 | 53 % | 86 % | 89 % | 0.690 | 168 |

## Decision

Production (`LoreIndex`) uses `HeadingChunker(64)` + `Bm25Retriever`. The retrieval command checks the
production config against a Recall@3 gate in CI (`--min-recall3 0.90`), and the report flags any drift between
production and the rule's recommendation.

## Notes on the result

- **The chunk limit barely matters here.** The heading chunker packs whole paragraphs, and most sections are one or
  two paragraphs, so limits of 40, 64 and 96 tokens give identical chunks (the report lists one of them). The
  eval will show when a lore change makes the limit matter.
- **The hybrid lost to plain BM25.** The hashing embedder is lexical (hashed unigrams and bigrams), so fusing it
  with BM25 adds a noisier second opinion on the same words. Hybrid retrieval earns its place with a semantic
  embedder, not before.
- **The one miss is a vocabulary gap.** "Why are the houses built on *stilts*?" against "the houses stand on
  oak *piles*". That is what a semantic embedding model fixes.
- **Small windows cut tokens but lose answers.** Large windows find everything by k=5 but cost 2.6× the tokens.

## Consequences and next experiment

- Plug a real embedding model in through `IEmbedder` and rerun. Adopt the hybrid only if it clears the same rule.
  The embedding calls would be priced in the same ledger.
- Add questions whose wording differs from the lore (paraphrases, synonyms) before trusting R@3 above 95 %: with
  36 cases, one question is 2.8 points.
