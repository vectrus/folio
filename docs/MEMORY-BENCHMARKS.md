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

## Copy-library smoke

A copy of the maintainer library was migrated in a temporary folder. The copy wrote `backups/*-pre-memory-v2`. Hide, restore, delete, trash restore, analyze, query, and session-source conversion ran on that copy only. The published `win-x64` folder contains the local map assets, including `three.module.min.js`.
