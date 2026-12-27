# Geometric memory benchmarks

Measured on the current local TF-IDF implementation before later milestones change production code. All libraries used a temporary root, never the maintainer's library.

Machine: Windows, Release build, `dotnet test` with `--artifacts-path` so a locked `Folio.dll` did not block the run.

Date: 2026-12-26.

## Evaluation set

Hand-written documents in `Folio.Tests`: 32 short texts, Dutch and English, several subjects, two near-duplicates, two grammar-heavy unrelated Dutch texts, two shop pages, a café note with diacritics, and one long chronicle with the answer after a long preface.

Queries: 29, including Dutch queries, a title mention, and a deep-fact query whose wording does not repeat the book title.

| Metric | Baseline |
|---|---|
| Recall@5 | 0.891 |
| Mean reciprocal rank | 0.908 |
| Dutch recall@5 | 0.867 |
| Dutch MRR | 0.955 |
| Queries with no expected hit in top 5 | 1 |

The miss is `hidden inventory observatory stairs vault key`. The chronicle is one 80-term vector, so the late passage never enters the node. The earlier query `Where is the vault key stored in Delft?` did return a long excerpt, but only because `Delft` is a title token and the mention check also reads the query text.

A query that names the book still works: `Query_FindsBookByMentionedTitle_AndReturnsLongerExcerpt`.

## Where the current code fails

| Finding | Measurement on this set |
|---|---|
| F1 circle projection | 32 of 32 nodes have radius 1.0 after `Project2D` |
| F2 Dutch stopwords | Unrelated grammar-heavy Dutch pair (*Fietsen in de regen* vs *Belastingaangifte*) cosine **0.299**, above `MinQuerySimilarity` 0.08. Content-heavy unrelated Dutch pair scored 0.010 |
| F3 tokenizer | `Café in Utrecht` stores `caf`, not `café` |
| F4 title boost | A long battery query that mentions a jump **starter** boosts 1 node (`Sourdough starter`) |
| F5 one vector per document | Deep-fact query returns no hit |
| F6 excerpt is the start | Same deep-fact query, when it misses, cannot show the passage. A title-token query can pull 8,000 characters from the start and accidentally include a late fact |
| Shop boilerplate | Two unrelated shop pages cosine **0.397**, driven by `winkelwagen` / `toevoegen` |

Related pairs still score above unrelated English pairs: LFP notes 0.483, warmtepomp/isolatie 0.515, sourdough vs bicycle 0.000.

Warm query on the 32-document eval library: about 8 ms.

## Synthetic library timings

Generator: `GeometricMemorySyntheticLibrary`, seed `20261226`. Benchmark trait `Category=Benchmark`. The large run is opt-in:

```
$env:FOLIO_RUN_MEMORY_BENCHMARK='1'
$env:FOLIO_MEMORY_BENCHMARK_ITEMS='1000'
dotnet test src/Folio.Tests/Folio.Tests.csproj -c Release --filter Category=Benchmark
```

Create time includes every incremental `AddMarkdownItem`, which currently reloads `memory.json`, recomputes all pairs, and rewrites the file.

| Operation | 200 items | 1,000 items | Later budget |
|---|---|---|---|
| Create library with incremental index | 16.4 s | 534.4 s | — |
| Load saved index, cold | 4.7 ms | 22.5 ms | ≤ 1 s |
| Query, warm | 35.6 ms | 118.2 ms | ≤ 50 ms |
| Full rebuild | 339 ms | 5.56 s | — |
| Index one added item | 142 ms | 1,601 ms | ≤ 200 ms |
| `EnsureCurrent` when counts match | 8.3 ms | 45.0 ms | — |

At 1,000 items the current code misses the warm-query and single-item index budgets. Load stays inside 1 s because `memory.json` is still small: one 80-term vector per node, no passages.

## How to reproduce the quality numbers

```
dotnet test src/Folio.Tests/Folio.Tests.csproj -c Release --filter FullyQualifiedName~GeometricMemoryEvalTests --logger "console;verbosity=detailed"
```

Look for `MEMORY_EVAL` and `MEMORY_DIAG` lines.

## After G1–G7

Measured on 2026-12-26, Release, temporary libraries only.

| Metric | Baseline | After G7 |
|---|---|---|
| Recall@5 | 0.891 | 0.978 |
| Mean reciprocal rank | 0.908 | 1.000 |
| Dutch recall@5 | 0.867 | 0.933 |
| Dutch MRR | 0.955 | 1.000 |
| Deep-fact excerpt contains the vault key | no | yes |
| Queries with no expected hit in top 5 | 1 | 0 |
| Warm query, 32-document eval library | about 8 ms | 6.7 ms |

| Finding | Status | Proof |
|---|---|---|
| F1 circle projection | Fixed | `GeometricMemoryG4Tests.Layout_IsNotConfinedToCircleOrSphere` |
| F2 Dutch stopwords | Fixed | `GeometricMemoryG1Tests.UnrelatedDutchGrammarTexts_ScoreBelowQueryThreshold` |
| F3 tokenizer | Fixed | `GeometricMemoryG1Tests.SkillRouter_KeepsLegacyTokenizerBehaviour` |
| F4 title boost | Fixed | `GeometricMemoryG1Tests.LongDocumentQuery_DoesNotBoostIncidentalTitleWords` |
| F5 one vector per document | Fixed | `GeometricMemoryG6Tests.DeepFact_IsFound_AndExcerptContainsIt` |
| F6 excerpt is the start | Fixed | `GeometricMemoryG6Tests.DeepFact_IsFound_AndExcerptContainsIt` |
| F7 staleness by count | Fixed | `GeometricMemoryG2Tests.ContentChange_WithoutCountChange_UpdatesIndex` |
| F8 quadratic rewrite | Fixed | `GeometricMemoryG2Tests.IncrementalUpdates_MatchFullRebuild` |
| F9 in-place write | Fixed | `GeometricMemoryG2Tests.InterruptedWrite_LoadsBackupIndex` |
| F10 connections not drawn | Fixed | `GeometricMemoryG5Tests.MapAssets_AreLocalAndUseTextContent` |
| F11 no safe remove | Fixed | `GeometricMemoryG3Tests.DeleteThenRestore_ReturnsSameTextImagesAndId` |

### Synthetic timings after passages

| Operation | 200 items | 1,000 items | Later budget |
|---|---|---|---|
| Create library with incremental index | 25.1 s | 693.0 s | — |
| Load saved index, cold | 0.2 ms | 0.2 ms | ≤ 1 s |
| Query, warm | 27.6 ms | 118.3 ms | ≤ 50 ms |
| Full rebuild | 420 ms | 6.10 s | — |
| Index one added item | 182 ms | 1,791 ms | ≤ 200 ms |
| `EnsureCurrent` when counts match | 15.4 ms | 68.9 ms | — |

Create is slower than the G0 baseline because each item now stores passages. At 200 items, warm query and single-item index stay inside the later budget. At 1,000 items, warm query is 118.3 ms and single-item index is 1,791 ms, both over budget. Load stays inside 1 s.

## Better ranking and evaluation over time (M1, M2)

Measured on 2026-12-27, Release. A query is now scored half by cosine and half by BM25, as a share of the best score that query could reach. Map edges, neighbours, and skill routing still use cosine only.

| Metric | Before | After |
|---|---|---|
| Three-word question, right document first (120 questions, invented texts of 1 to 120 passages) | 0.758 | **0.933** |
| The same on a copy of the maintainer library (109 questions) | 0.761 | **0.972** |
| Recall@5 / MRR, existing set | 0.978 / 1.000 | 0.978 / 1.000 |
| Dutch recall@5 / MRR | 0.933 / 1.000 | 0.933 / 1.000 |
| Long held-out paragraph, right document first (100) | 0.940 | 0.940 |
| Current note in the top 5 (10 questions) | 1.000 | 1.000 |
| Current note above its outdated version (5 questions) | 0.200 | 0.200 |
| Hits that are irrelevant | 0.515 | 0.515 |
| Nothing returned when there is no answer (8 questions) | 0.500 | 0.500 |

The last three rows did not improve. Memory knows no dates, and it still fills free places with weak hits. Those are proposals M3 and M5, both measured below.

**Weight.** 0.3, 0.5, 0.7, and 0.85 were tried. More BM25 helps short questions further (0.958 at 0.7), but recall on the existing set then drops to 0.957. So 0.5 it is.

**Threshold.** `MinQuerySimilarity` stays 0.03: 0.06 already lowers Dutch recall to 0.867. The 0.42 title boost and the 0.03 source preference also stay, because the combined score is again between 0 and 1 and no metric asked for a change. They were not swept separately.

**Speed.** On copies of the maintainer library, old and new code in turns, three times: a query went from about 60 ms to 43 ms. Scoring itself takes about 5 ms longer. The gain comes from `guidance/RULES.md`, which was rewritten each time projects were listed and no longer is. The budget of 50 ms at 1,000 items is still missed; that is proposal M6.

**Correction.** The "Load saved index, cold" values of 0.2 ms above measured the index already in memory. The benchmark now clears it first. At 200 items a truly cold load takes 48 ms.

Look for `MEMORY_SHORT` and `MEMORY_TIME` in the output of `GeometricMemoryTimeEvalTests`.

## Fewer, better hits (M5)

Measured on 2026-12-27, after M2. Sessions now get hits in two steps. First: does any hit cover at least 35% of the question's word weight, or share at least 3 different words with it? If not, memory returns nothing. Then: hits below 12.5% of the best score are dropped, and connected neighbours need a similarity of at least 0.15 instead of 0.03. Near-duplicates share one place, and the hit names them.

| Metric | After M2 | After M5 |
|---|---|---|
| Nothing returned when there is no answer (8 questions) | 0.500 | **1.000** |
| Hits that are irrelevant, over-time set | 0.515 | **0.360** |
| Hits that are irrelevant, existing set, English / Dutch (offline comparison) | 0.52 / 0.30 | **0.18 / 0.19** |
| Recall@5 / MRR, existing set | 0.978 / 1.000 | 0.957 / 1.000 |
| Dutch recall@5 / MRR | 0.933 / 1.000 | 0.867 / 1.000 |
| Three-word question, right document first | 0.933 | 0.933 |
| Hits for a long text, copy of the maintainer library | 6.0 | 4.9 |
| Time for a long text, same copy | about 50 ms | about 53 ms |

**The recall loss is one document of 46.** `Dijken en waterkering` used to appear for a question about polders as a neighbour with similarity 0.036. Half of the irrelevant neighbours score 0.058 or higher, so no limit can keep this one and drop those.

**Cut-off.** 0.08 to 0.15 were tried in small steps, and 0.25. Results are the same from 0.125 to 0.14. At 0.15 and above, two more documents are lost.

**Limits.** The first step rarely stops a long text: it nearly always shares 3 words with something. So a whole document on a subject you have nothing about can still bring weak hits. The values were chosen on these same small sets.

Searching in the Memory window and the memory search dialog still shows weak hits and every copy, because there a person judges the list.

**Correction.** When two near-duplicates were both returned, each was marked as a copy of the other and both passages were left out of the prompt. The passage is now always included. Texts that differ in a number or a word such as "not" stay two hits, and each says what differs.

## Dates and replacements (M3)

Measured on 2026-12-27. Every hit now shows when it was added to Folio and when its text last changed. An item can be marked as replaced by a newer one.

| Metric | Not marked | Marked |
|---|---|---|
| Current note above its outdated version (5 questions) | 0.200 | **1.000** |
| Right subject first (MRR, 10 questions) | 1.000 | 1.000 |

Without a mark the order does not change, on purpose: age alone never lowers a hit, because an old book is not a stale book. The older hit does say that a newer one on the same subject was found.

**Same subject** means a likeness of 0.35 or more. In the over-time set, the seven pairs on one subject score 0.41 to 0.67 and other pairs at most 0.29. In the existing set, some related pairs score as low as 0.14, so the remark can be missing. The dates are always there.

## Copy-library smoke

A copy of the maintainer library was migrated in a temporary folder. The copy wrote `backups/*-pre-memory-v2`. Hide, restore, delete, trash restore, analyze, query, and session-source conversion ran on that copy only. The published `win-x64` folder contains the local map assets, including `three.module.min.js`.
