# Proposal: a dreamstate for Folio memory

Status: D1 built on 2026-12-27. D2 to D4 are still proposals.
Companion: [PROPOSAL-GEOMETRIC-MEMORY-PAPER.md](PROPOSAL-GEOMETRIC-MEMORY-PAPER.md).

## Conclusion

Worth building, with one change to the idea. Sleep does not only flush out garbage: it **selects** what to keep, connects it, and lets the rest fade. The AI evidence agrees. Removing duplicates is safe, forgetting should be reversible, and letting a model rewrite memories is the risky part.

So: while Folio is idle, it examines a snapshot of memory, tests its own clean-up ideas, and leaves a short **morning report**. Nothing changes until you accept it, and every change can be undone.

The timing matters. The real library has 11 indexed items and no near-duplicates, so there is little garbage to flush today. The value now is in checking and connecting; cleaning pays off as the library grows.

## Research: sleep

| Finding | Strength | Design lesson |
|---|---|---|
| **Down-selection.** Learning strengthens connections while awake; sleep weakens most of them again, which favours integration and "smart" forgetting ([Tononi & Cirelli 2014](https://pubmed.ncbi.nlm.nih.gov/24411729/)) | Influential, still debated against replay theories | Lower the rank of weak material; do not erase it |
| **Tagging.** In mice, brain ripples while awake predicted which experiences were replayed in sleep ([Yang et al. 2024](https://pmc.ncbi.nlm.nih.gov/articles/PMC10659301)) | Good, but correlational | What you *use* by day should guide the night |
| **Active forgetting.** In mice, silencing MCH neurons during REM sleep improved memory ([Izawa et al. 2019](https://pubmed.ncbi.nlm.nih.gov/31604241/)) | Causal, mice only | Forgetting is a function of its own, not a failure |
| **Reverse learning.** Dreams remove unwanted patterns ([Crick & Mitchison 1983](https://www.doi.org/10.1038/304111A0)) | A hypothesis with little direct evidence | Closest to the "garbage" idea; inspiration, not proof |

The sleep sources were read as abstracts and summaries, not in full. The brain is a metaphor here. It does not prove that a software design works.

## Research: AI systems

| Work | Result | Lesson |
|---|---|---|
| [Useful Memories Become Faulty](https://arxiv.org/abs/2605.12978) | Repeated model rewriting first helps, then harms, and can end below having no memory. Keeping raw episodes did better | **Never replace a source with a summary** |
| [Human-Inspired Memory](https://arxiv.org/html/2605.08538v1) | Without a model: 58% smaller store at 97.2% retention precision on one dataset. On questions, removing duplicates scored about the same as keeping everything (76.8% and 78.4%); aggressive merging fell to 48.4% | Remove duplicates, do not merge |
| [MemDream](https://arxiv.org/html/2609.34545v1) | Tests its own memory with questions answered by stored text. Fading instead of deleting was its most important part (F1 55.1, without it 41.0). Too many rounds hurt | Self-test, fade, stop early |
| [SCM](https://arxiv.org/html/2604.20943v1) | Sleep phases and forgetting; small self-made test. Switching off its "REM dreaming" had no measurable effect | Do not build free association on this evidence |
| [Claude Dreams](https://platform.claude.com/docs/en/managed-agents/dreams) | Writes a separate new store and never changes the input, so it can be reviewed or discarded | **Propose, never overwrite** |

The four papers are preprints and use different tests, so their numbers cannot be compared with each other. Only the abstract of the first was read; the other three were read as machine-made extracts of the full text. Check a number at the source before quoting it elsewhere.

## Test in Folio: what does garbage cost?

The evaluation library, with three near-identical copies added for 29 of its 32 documents:

| | Clean | With copies | Copies hidden |
|---|---|---|---|
| Recall@5 | 0.978 | 0.957 | 0.978 |

The right document was still found. But 98 of 170 result places (58%) went to copies, crowding out other material. **Garbage costs variety and prompt space more than findability.** Hiding the copies restored the score.

This tests one kind of garbage. M5 in the companion proposal also reduces it, at query time.

## Fixed rules

From `MORAL.md` ("Nothing is sent, published, or deleted unless the person decides so") and the exclusions in [ORCHESTRATOR-GEOMETRIC-MEMORY.md](ORCHESTRATOR-GEOMETRIC-MEMORY.md):

1. No deletion. The strongest action is **Hide from memory**, which already exists and can be undone.
2. No model or network call unless you start it.
3. No source text is changed, merged, or replaced.
4. "Not used" is never enough reason on its own. A rare book may matter once in five years.
5. Private projects are examined only within themselves.

## How a dream works

| Phase | What happens | Reuses |
|---|---|---|
| 1. Fall asleep | Folio is idle and enough has changed. Take a snapshot; stop at once when you return | `GeometricMemoryStore.Load()` |
| 2. Replay | Note which items were used since the last dream | New: a small local usage log |
| 3. Sort | Find candidates, each with a reason | `GeometricMemoryAnalyzer` |
| 4. Connect | Suggest links between items that were used together or share rare terms | Neighbours, "Possible gaps" |
| 5. Self-test | Take sentences from stored text as questions. Compare retrieval before and after the suggestions. Drop any suggestion that makes it worse | New |
| 6. Wake up | Show the report: accept, reject, or "never suggest again" for each line | `HideFromMemory`, `RestoreToMemory` |

`GeometricMemoryAnalyzer.Analyze` cannot be called as it is: it updates the index and saves the map layout. D1 needs a version that works on the snapshot and writes nothing.

### What counts as garbage

| Candidate | Evidence | Suggestion |
|---|---|---|
| Near-duplicate | Score of 0.90 or more, the existing limit | Hide one. Prefer keeping the original source and the used copy |
| Empty or failed import | No real text, or unreadable | Hide, or import again |
| Web-shop and menu text | Mostly boilerplate words | Hide |
| Outdated note | You marked a successor (M3) | Hide the old one |
| Derived item whose source changed or disappeared (M4) | Stored content hash | Show only; you decide |
| Isolated item | No meaningful connection | **Not garbage.** Show under "stands alone" |

### The usage log

Folio does not record use today, so replay has nothing to work from. Store locally, per item: times returned, opened, or added to a session, and when last. Do not store query text. "Returned" counts least, because otherwise popular items make themselves more popular. The log can be switched off and cleared.

## Phases

### D1. Dream on demand (built)
A **Dream now** button and a report, without the usage log. Phases 1, 3, 5, and 6.

- **R1** Planted duplicates, empty items, and shop pages are found; a planted rare, isolated source is not suggested for hiding.
- **R2** Without acceptance, library and index files are byte-identical before and after.
- **R3** Accept, then undo, restores the same query results.
- **R4** No model or network call.
- **R5** An item changed during the dream is skipped, not acted on.

Each rule has a test in `MemoryDreamTests`. Choices made while building:

- Term matching ignores numbers and words such as "not". Texts that differ in those are shown as "alike, but not the same" and never offered for hiding.
- Focus items and published items are never suggested.
- An unreadable item is mentioned, not offered, because it may only be open elsewhere.
- "Never suggest again" holds until the text changes.
- Since M3, an item you marked as replaced is suggested too, as long as the newer one is in memory. The self-test asks no questions from the replaced text; the report says how many of its sentences the newer one lacks.
- In a very small library, two short notes that differ in a few words can stay under 0.90 and be missed.
- On a copy of the real library (12 items) the dream took 0.8 seconds, suggested nothing, and changed no file.

### D2. Usage log
- **R1** No query text on disk. Switching it off stops logging, and clearing it removes the data.
- **R2** Use protects an item from suggestions; lack of use alone never triggers one.

### D3. Dream while idle
Off by default. Suggested start: 15 idle minutes, mains power, and at least 10 changed items or 7 days since the last dream. These are starting values, not measured optima.

- **R1** Stops within 1 second when you return.
- **R2** No UI block above 50 ms.
- **R3** At most one report waiting, and no pop-up.

### D4. Dream insights with a model (optional, decide later)
You choose a theme and press Start. The model suggests connections or contradictions, quoting the exact passages. A quote that is not literally in the source is rejected. The result is a new, model-made note, hidden from memory by default. This phase carries the main risk found in the research, so it needs its own approval.

## Order and risks

Do M1 (evaluation) first, then D1. M3 and M4 supply the "outdated" and "source changed" candidates; until then D1 works without them. D2 can start early, because a log is only useful once it has history.

| Risk | Answer |
|---|---|
| Something valuable gets hidden | Suggestions only, self-test, undo |
| The report becomes nagging | "Never suggest again", at most one report, off by default |
| The self-test is too easy, since its questions come from stored text | Treat it as a safety check, not proof of quality; M1 judges quality |
| The near-duplicate check compares all pairs | Use shared terms to find candidates before the library grows large |

## Decision needed

D1 was approved and built. Decide on D2 and D3 once the first reports show whether the suggestions are useful.
