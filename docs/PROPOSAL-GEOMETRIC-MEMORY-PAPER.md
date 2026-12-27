# Proposal: what Folio can use from "Memory Has Geometry"

Status: M1 to M5 built on 2026-12-27, results in [MEMORY-BENCHMARKS.md](MEMORY-BENCHMARKS.md). M6 is still a proposal.
Companion: [PROPOSAL-DREAMSTATE.md](PROPOSAL-DREAMSTATE.md).

Source: Liu, Yu, Qiu, Yang, King, *Memory Has Geometry: Non-Uniform Geometric Memory for Long-Horizon Personalized AI*, [arXiv 2609.17969](https://arxiv.org/abs/2609.17969), ICDM 2026 BlueSky track.

## Conclusion

The paper is worth using for its **questions and its test protocol**, not for its geometry. It is a vision paper: no experiment, no code, no measured gain. It asks how an assistant tracks a changing *person*. Folio mainly retrieves *documents*, so only part of it transfers.

Four ideas fit Folio: know what is current, let a change reach what was derived from it, say "nothing relevant" when that is true, and test memory over time. Hyperbolic space and learned metrics do not fit now.

Testing the paper's ideas also exposed two improvements that do not come from it: better ranking for short queries, and a faster query path.

## What the paper says, against what Folio does

| Paper | Folio today | Use it? |
|---|---|---|
| Similarity should differ per region, not follow one global measure | One TF-IDF cosine and one threshold (`MinQuerySimilarity` 0.03) | Tested in a simple form; no reliable gain (below) |
| Memory is a path through time; estimate the current state | `GeometricMemoryNode` has no date, and prompts show none | **Yes**, as dates and "newer item exists" |
| A deletion must also invalidate derived states | A summary stays in memory, unmarked, after its source is deleted | **Yes** |
| Changing one area must not disturb unrelated memory | Adding an item recalculates IDF for the whole library | Yes, as a test |
| Uncertainty tells a system when to abstain | Free places are filled with weak neighbours | **Yes** |
| Test with drift, exceptions, dormant projects, and real changes | The evaluation set has no time in it | **Yes, first** |
| Hyperbolic or mixed-curvature space, learned metrics, trajectory integrals | 3D map is a projection; lines carry similarity | No |

## Measurements

Run on 2026-12-27 against a scratch copy of the code. The real library was copied; the original was only read. It has 11 indexed items and 860 passages, 404 of them from one book.

**1. The current evaluation set cannot show improvement.** It reproduces at recall@5 0.978 and MRR 1.000. There is almost no room left.

**2. Ranking.** Real library, 11 documents. *Short*: random words from a passage, and the right document should come first. *Long*: a whole passage as the query, with that passage and its surroundings removed from the index.

| Right document first | Short, 3 words (n=294) | Short, 5 words (n=294) | Long, held out (n=213) |
|---|---|---|---|
| Current scoring | 77.2% | 93.5% | 76.5% |
| Local scaling (paper's idea, simplest form) | 82.7% | 95.6% | 74.2% |
| BM25 | **96.6%** | **99.7%** | 78.9% |

- BM25, a standard keyword formula, clearly wins on short queries. On long queries the difference is too small to call.
- On the evaluation set, ranking alone gives BM25 recall@5 0.911 against 0.933 for current scoring. It must be combined with the document score, not simply swapped in.
- Local scaling helps short queries, hurts long ones, and never beats BM25.
- Limits: one small library, and the short queries use words that occur in the target. Real user queries do not always do that.

**3. Weak hits take up the prompt.** Over the 29 evaluation queries, "connected to" neighbours filled 21 places and 2 were relevant. About half of all excerpt text (49%) came from items not marked relevant.

**4. Time and derivation.** Two notes that contradict each other, one from 2025 and one from 2026: the 2025 note ranked first, with no date in the prompt. After deleting a source, its summary was still returned with no sign that the source was gone.

**5. Speed.** Most query time is not search. It is checking whether the library changed.

| | Query | Of which the check |
|---|---|---|
| Real library | 77 ms | 58 ms |
| 200 items | 65 ms | 55 ms |
| 1,000 items | 108 ms | 88 ms |

The "Load saved index, cold" figure in [MEMORY-BENCHMARKS.md](MEMORY-BENCHMARKS.md) (0.2 ms) measures a copy already in memory. A true cold load at 1,000 items took 87 ms, still far inside the 1 s budget.

## Proposed work

In this order. Each step can stop on its own.

### M1. Evaluation over time (built)
Add to `Folio.Tests` a dated set based on the paper's validation protocol: a lasting preference, a one-off exception, gradual change, a dormant project that resumes, and a real change. Add short-query, near-duplicate, and "no answer exists" cases. Correct the cold-load benchmark.

- **R1** Current code scores visibly below perfect, so later steps can be judged.
- **R2** Reports: right document first, outdated item ranked above its successor, share of irrelevant prompt text, correct "nothing found".

### M2. Better ranking (built)
Combine BM25 passage scores with the existing document score.

- **R1** Short queries improve clearly; no loss on the existing set, Dutch or English.
- **R2** `MinQuerySimilarity`, the 0.42 title boost, and the 0.03 source preference are recalibrated. BM25 scores are not between 0 and 1, so the old values lose their meaning.
- **R3** Skill routing and map edges keep their current scoring.

### M3. Dates and successors (built)
Store created and changed dates on each node. Show the date with every hit. When two hits are on the same subject and differ in age, say so. Let the user mark "this replaces that".

- **R1** The dated contradiction from measurement 4 shows both dates.
- **R2** Age alone never lowers a source. An old book is not a stale book.

Built differently in one way: the dates are read from the library at each query instead of stored in the memory index, so they cannot go out of date.

### M4. Changes reach derived items (built)
Record the source's content hash when a summary, discussion, or article is saved. If the source changes or disappears, label the derived item "source changed" or "source removed". Do not hide or rewrite it.

- **R1** Both cases show the label in results and in the Library window.
- **R2** Unrelated items keep their text, labels, and visibility.
- **R3** Older items without a stored hash say "unknown", not "current".

Two details: an older item does say "changed" when Folio saved a new text for its source later, and "removed" when the source is gone. Models are told how many sources changed, but not which, because a source can be in a private project.

### M5. Fewer, better hits (built)
Give near-duplicates one place together. Add connected neighbours only above a higher threshold. Return fewer hits, or none, when the evidence is weak.

- **R1** Less irrelevant prompt text on M1, without losing recall.
- **R2** Queries without an answer return nothing.

R2 is met for short questions. R1 is met except for one document of 46, explained in the benchmarks.

### M6. Faster checks
Keep the project list in memory and re-read only what changed on disk.

- **R1** Warm query at 1,000 items is at most 50 ms, the existing budget.
- **R2** Edits made outside Folio are still noticed.

## Not proposed

- **Hyperbolic or learned geometry.** It needs training data that one personal library does not have, and the paper shows no gain. Reconsider if someone publishes results, or once G9 embeddings exist and M1 can judge them.
- **Guessing the user's current state or preferences.** `MORAL.md` says facts and opinions come from the author.
- **Local scaling as a separate feature.** The test does not support it.

## Found along the way

`memory/brief.md` lists the title and key terms of every indexed item, including those in projects set to **Only models on this computer**. Folio does not read the file itself, but its text tells agents to read it first. An online agent could therefore see private titles. This was reproduced in a test library. No project in the real library is private today. Fixed on 2026-12-27: the brief now names shared projects only.

## Decision needed

M1 to M5 were approved and built. M6 (faster checks) remains.
