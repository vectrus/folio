# Orchestrator prompt: Folio geometric memory

**How to use:** Paste this entire document (or from "Parent agent instructions" downward) into a new Cursor Agent chat with the Folio workspace open. The parent agent owns sequencing. It must not skip phases or silently implement excluded items.

**Repo:** local clone of this repository (`mdreader` / Folio)
**App:** WPF .NET 9, `src/Folio.App`
**Build / test:** `dotnet build Folio.sln -c Release` and `dotnet test Folio.sln -c Release`. This repo has no Docker or compose file; do not add one.
**Baseline when this plan was written:** 274 tests passed, 0 failed.

## Goal

A fast, local geometric memory that serves research:

1. **See it.** A rotatable 3D map with visible connections, where every connection can explain itself.
2. **Control it.** Hide an item from memory, delete it, and undo either.
3. **Understand it.** Analyze clusters, bridges, orphans, near-duplicates, and gaps.
4. **Use it.** Research receives the relevant passage, not the first lines of a loosely related document.

---

## What is wrong today (verified in code and on a real library)

Measured read-only on an 11-node, mostly Dutch and English library. Fix the causes; do not decorate them.

| # | Finding | Where | Effect |
|---|---|---|---|
| F1 | `Project2D` divides each point by its own length | `GeometricMemoryMath.Project2D` | Every node lands on a circle of radius 1.0 (11 of 11 measured). The angle comes from term-hash bits, so position says almost nothing about similarity |
| F2 | Stopwords are English only | `GeometricMemoryMath.Stopwords` | Dutch texts match on `het`, `een`, `niet`, `dat`. Without common Dutch stopwords the strongest pair drops from 0.752 to 0.146 and another from 0.290 to 0.005. An English pair stays at 0.492 |
| F3 | Tokenizer accepts `[a-z0-9]` only | `TokenRegex` | Words with diacritics are split or lost |
| F4 | The title-mention boost also checks `queryText`, which during research holds the whole document | `Query`, `TitleOrTokenMentioned` | Any 5+ letter title word found anywhere in the document lifts a node to 0.42 and grants an 8,000-character excerpt. With each item as the document, 3 to 9 of the other 10 nodes were boosted |
| F5 | One 80-term vector per document, however long | `MaxTermsPerNode`, `UpsertNode` | A 350,000-character book is one point |
| F6 | An excerpt is the start of the document | `MakeExcerpt` | Research gets title pages and prefaces, not the matching passage |
| F7 | Staleness compares node counts only | `EnsureCurrent` | Changes that keep the count are missed. An unreadable item is counted but never indexed, so every query triggers a full rebuild |
| F8 | Every add or remove recomputes all pairs and rewrites the full JSON; every query re-reads it | `RecomputeGeometry`, `LoadUnlocked` | Quadratic cost, on the UI thread |
| F9 | `memory.json` is written in place, and a failed load returns an empty index | `SaveUnlocked`, `LoadUnlocked` | A crash during a write loses the index silently |
| F10 | Connections exist in `Neighbors` but are never drawn; search filters the list, not the map | `MemoryWindow.DrawMap` | The geometry is invisible |
| F11 | The Memory window cannot remove anything. `LibraryStore.RemoveItem` deletes the file permanently, leaves `<id>_images` behind, and the Library window calls it without asking | `LibraryStore.RemoveItem`, `LibraryWindow.RemoveItem_Click` | No safe way to clean memory |

---

## Parent agent instructions

You are the **parent orchestrator**. Implement **in order G0 → G9**. The maintainer approved G9 on 2026-12-26. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (`dotnet test` plus the milestone acceptance).
2. Advance only when every **Acceptance (R*)** is met.
3. Write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.

### Safety rules

- **Never delete a database or a library.** Never wipe `%AppData%\Folio`, `Documents\Folio\Library`, or a custom library root.
- **Back up before altering.** Before the first schema migration of a library, copy `memory/`, `library.json`, and every `project.json` to `<LibraryRoot>/backups/<utc>-pre-memory-v2/`. If the backup fails, do not migrate.
- Tests and experiments use a temporary library root, as `GeometricMemoryTests` does. Never the user's library.
- Start from a new branch off `main` (at `79c147f` or later). Run `git status` first. If there are changes you did not make, including untracked plans in `docs/`, do not discard, stash, or commit them.
- Do not commit or push unless asked. Never commit API keys, or library titles and text.

- `docs/ORCHESTRATOR-MODEL-PROVIDERS.md` is a separate program that also edits `ResearchWindow`, `BlogWindow`, settings, and the docs. Do not run both in the same working tree at the same time.

### Do not break

- Check existing methods before adding new ones. Reuse `LibraryRootLocks`, `LibraryContentIdentity`, `TextChunker`, `SessionSourceIngest.FromMemoryHit`, `MemorySearchDialog`, `WebViewEnvironment`, and `PromptContextPacker`.
- Keep existing public signatures of `GeometricMemoryStore`, `LibraryStore`, and `MemoryLibraryStore` working. Add optional parameters or overloads.
- `Load()` directly after an add must still return the node with its neighbours; tests rely on it.
- `FolioSkillRouter` shares `BuildTermFrequency` and `TopConcepts`. If better tokenizing changes skill routing, give the router its own overload with the old behaviour.
- A memory failure must never break a library write (`TrySyncMemory`).
- Context priority stays: document > guidance > session sources > library > memory > further reading > web.
- `MORAL.md` stays on. Neighbours are nearby, not proven. Models wait for a human start.

### Work split (if using subagents)

| Work | Prefer |
|---|---|
| Index, layout, and retrieval design | `architect` |
| Implementation | `coder` |
| Break / verify, benchmarks | `tester` |
| Go/no-go | parent |

G5 (map UI) can run beside G6 (passages) once G4's data contract is fixed. Everything else is sequential, because it touches `GeometricMemoryStore`.

### Excluded

- Cloud embedding APIs, a vector database, SQLite, any server process
- Loading scripts from a CDN; Folio must work offline
- Automatic deletion, automatic merging, or model calls without a human start
- Changes to `DeleteProject` behaviour
- Neural embeddings before G9; G9 allows local ones only

---

## Target architecture

```
LibraryStore (source of truth: project.json + files/*.md)
  → change fingerprint (id, content hash, title, project, hidden)
  → MemoryIndex: one immutable snapshot per library root, shared in-process
       documents   sparse TF-IDF vectors
       passages    sparse vectors + heading path + character range
       postings    term → passages, so a query touches only matching entries
       edges       similarity, derived-from, linked project
       layout      x, y, z (computed for the map only, cached)
  → Query (research)   → passages with a reason
  → Graph (map)        → nodes, edges, clusters
  → Analyze            → local report
```

### Decisions already made

| Decision | Choice | Why |
|---|---|---|
| 3D renderer | three.js inside WebView2 | WebView2 is already a dependency. Instanced points and batched lines suit thousands of nodes; WPF `Viewport3D` has no native line primitive. three.js is MIT |
| Storage | `memory.json` for nodes plus a versioned binary sidecar for passage vectors | Everything in it is derived and can be rebuilt. No database needed |
| User choices | `HiddenFromMemory` on `LibraryItem` in `project.json` | It must survive a rebuild, so it cannot live in the derived index |
| Edges vs. positions | Edges come from real similarity, never from 3D distance | Any 3D projection distorts. Lines carry the truth; positions are an overview |

### Performance budgets

Synthetic library: 1,000 items and 20,000 passages. Release build. These are targets, not measurements; G0 measures the current code. If a budget proves unrealistic, report the number instead of hiding it.

| Operation | Budget |
|---|---|
| Query, warm | ≤ 50 ms |
| Index one added or changed item (excluding file import) | ≤ 200 ms |
| Load a saved index, cold | ≤ 1 s |
| Longest UI-thread block caused by memory | ≤ 50 ms |
| Map with 2,000 nodes and 10,000 edges, while rotating | ≥ 50 fps |

---

## G0: Baseline and safety net

### Goal
Make "better" measurable before changing anything.

### Implementation notes
- Add a retrieval evaluation set to `Folio.Tests`: about 30 short documents you write yourself, in Dutch and English, over several subjects, with about 25 queries and their expected documents. Include Dutch texts on unrelated subjects, a long document with the answer deep inside, and near-duplicates.
- Report recall@5 and mean reciprocal rank.
- Add a synthetic library generator with a fixed seed, and a benchmark that prints timings. Mark it with a test trait so CI does not fail on a slow runner.
- Record current results in `docs/MEMORY-BENCHMARKS.md`.

### Acceptance
- **R1** Existing tests stay green.
- **R2** Baseline quality and timings are recorded, including where the current code fails.
- **R3** No production code changed.

---

## G1: Correct the text geometry

### Goal
Similarity reflects subject, not grammar. Fixes F2, F3, F4.

### Implementation notes
- Tokenize Unicode letters and digits (`\p{L}`, `\p{N}`), normalized, with diacritics folded for matching.
- Add a Dutch stopword list. Apply Dutch and English lists together, because documents mix both. Watch for words that are filler in one language and meaningful in the other.
- Select the top terms per document by TF × IDF, not by raw count.
- Down-weight web-shop and navigation boilerplate; imported pages currently yield concepts such as `winkelwagen` and `toevoegen`.
- Mention boost: check `mentionText` only, never the full document. Match whole words. One generic title word is not a mention; require the full title or a rare term by IDF.
- Recalibrate `MinQuerySimilarity` against the evaluation set.

### Acceptance
- **R1** Two Dutch texts on unrelated subjects score below the query threshold.
- **R2** Dutch texts on the same subject are still neighbours.
- **R3** A long document used as the query does not boost nodes through incidental title words.
- **R4** Asking for a book by title still finds it (`Query_FindsBookByMentionedTitle_AndReturnsLongerExcerpt`).
- **R5** Skill router tests pass unchanged.
- **R6** Recall@5 and MRR are at least the baseline, and higher on the Dutch queries.

---

## G2: Fast, reliable index

### Goal
Incremental, crash-safe, off the UI thread. Fixes F7, F8, F9.

### Implementation notes
- Hold one immutable snapshot per normalized library root, next to `LibraryRootLocks`. Readers take the snapshot without waiting for writers.
- Store vectors as sorted term-id and weight arrays with a precomputed norm. Use postings for queries and nearest neighbours instead of comparing all pairs.
- Replace the count check with a fingerprint per item. Update only what differs. Detect edits made outside this process.
- Record unreadable items as skipped, with a reason, so they stop triggering rebuilds. Show them in the Memory window.
- Save to a temporary file, flush, then replace. Keep the previous file as `.bak`. When loading fails, try `.bak`, then rebuild, and say so.
- Raise `SchemaVersion` to 2 and make the backup described under Safety rules.
- Add async paths with cancellation for rebuild and query. Move the calls in `MemoryWindow`, `MemorySearchDialog`, `LibraryWindow`, `ResearchWindow`, and `BlogWindow` off the UI thread.

### Acceptance
- **R1** Changing content without changing the item count updates the index.
- **R2** An unreadable item causes no rebuild on the second query.
- **R3** An interrupted write leaves a loadable index.
- **R4** Incremental updates give the same nodes and neighbours as a full rebuild (test with random adds, edits, and removes).
- **R5** Parallel adds and queries on one root lose nothing.
- **R6** A version 1 library migrates, and the backup exists.
- **R7** Query, index, and load budgets are met, or the measured gap is reported.

---

## G3: Remove things from memory

### Goal
Clean up memory without fear. Fixes F11.

### Two different actions, named clearly

| Action | What happens | Undo |
|---|---|---|
| **Hide from memory** (default) | The item stays in its library project. Research, Blog, and the map no longer use it | **Show hidden** → **Restore to memory** |
| **Delete from library…** | The item leaves its project and moves to Folio's trash | **Trash…** → **Restore** |

### Implementation notes
- Add `HiddenFromMemory` to `LibraryItem`. Respect it in rebuild, incremental indexing, and the fingerprint. Without this, the next rebuild brings the item back.
- Hiding a canonical item also covers its internal links. Copy the flag in `PromoteLinkToCanonical`.
- Adding the same content again through an explicit **Add to memory** action restores a hidden item and says so. Automatic session saves (`TrySaveToMemory`) do not restore it.
- Trash is `<LibraryRoot>/trash/<utc>-<itemId>/` with the item record, the Markdown, and its `_images` folder. `LibraryStore.RemoveItem` uses it, so the Library window and quick notes become safer too. Write the trash copy before removing the original; if that fails, stop.
- Restore returns the item with the same id to its project, or to the Geometric memory project if the original is gone.
- If other projects link to the item, name them. Offer "remove here" (a linked project keeps the text, and it stays in memory) and "remove everywhere".
- Support multi-select, the Delete key (hides), and a context menu. Confirm deletion with title and count. Emptying the trash is a separate, confirmed, manual action.
- Log hide, restore, and delete in provenance.

### Acceptance
- **R1** A hidden item stays hidden after Rebuild and restart, and still opens from its project.
- **R2** Hidden and deleted items never appear in `Query`, `brief.md`, or prompts.
- **R3** Delete then Restore returns identical text, images, and id.
- **R4** Deleting an item that other projects link to never loses their text.
- **R5** If writing to the trash fails, nothing is deleted.
- **R6** Existing remove, link, and dedup tests pass.

---

## G4: Honest 3D layout and typed connections

### Goal
Produce the data for a map where distance means something. Fixes F1.

### Implementation notes
- Start positions from a deterministic PCA of the document vectors. Refine with a fixed number of force steps on the nearest-neighbour graph. Fixed seed.
- When items change, start from the saved positions so the map does not jump.
- Compute in the background with cancellation, only when the map needs it. Queries never wait for it. Above about 2,000 nodes, use an approximation such as Barnes-Hut.
- Edge types:
  - **Similar**: cosine above a threshold, at most 6 per node, with the strongest shared terms as the explanation
  - **Derived from**: `DerivedFromItemIds`, such as a source and its summary
  - **Linked**: the same item used by another project
- Assign clusters with a deterministic community algorithm. Name each by its most distinctive terms.
- Fill `X`, `Y`, and a new `Z`. Drop map coordinates from prompts, `brief.md`, and `DisplayLabel`; they cost tokens and tell a model nothing.

### Acceptance
- **R1** Nodes are no longer confined to a circle or sphere surface.
- **R2** The same library gives the same layout twice.
- **R3** Neighbour preservation (share of true top-5 neighbours that are also top-5 in 3D) is reported and clearly beats the old projection.
- **R4** Adding one item to a 200-item library leaves most nodes near their old position.
- **R5** Every similarity edge has a score and shared terms. Derived edges match the library.
- **R6** Libraries with 0, 1, 2, and 3 items, and with identical documents, work without NaN.

---

## G5: The 3D map

### Goal
Rotate, zoom, and follow connections. Fixes F10.

### Implementation notes
- Add `Assets/memory-map/` with page, script, and style, plus a pinned local copy of three.js with its licence. `Assets\**` is already copied to build output and by the installer.
- Load through `WebViewEnvironment` and a virtual host, as `MarkdownTabView` does. Create WebView2 on `Loaded`, not in the constructor, so STA window tests keep working. Dispose it on close.
- Send data with `PostWebMessageAsJson`. Titles are untrusted text: use `textContent`, never HTML. Add a content security policy, block navigation and outside requests, and check every id the page sends back.
- WebView2 draws above WPF content, so labels, legend, and tooltips belong in the page.
- Use instanced nodes and batched lines. Render only when something changes or moves; idle cost should be near zero.
- Give `MemoryWindow` an optional `LibraryStore` parameter so tests can use a temporary root.

### Interaction
- Drag to rotate, scroll to zoom, right-drag to pan, **Reset view**, and a **2D / 3D** switch.
- Hover shows title, project, and kind. Selecting a node highlights its connections and fades the rest.
- Selecting a line shows why two items are connected: type, score, shared terms.
- Colour by project or cluster; shape or outline by kind. Do not rely on colour alone.
- A minimum-strength slider, and a toggle per edge type.
- Search filters the list and highlights the map.
- Map and list selection stay in sync. Double-click opens the item. The context menu offers Open, Hide from memory, and Delete.
- Make the map the largest part of the window, with list and details beside it.
- No auto-rotation by default; respect the reduced-motion setting. Everything remains possible from the list with a keyboard.
- If WebView2 or WebGL is unavailable, keep a simple 2D canvas and explain why.

### Acceptance
- **R1** The map rotates, zooms, and draws connections with networking disabled.
- **R2** Selection syncs both ways, including after a filter, hide, or restore.
- **R3** A title such as `<img src=x onerror=alert(1)>` appears as plain text.
- **R4** Opening and closing the window 20 times leaves no growing number of WebView2 processes.
- **R5** The frame-rate budget is measured and recorded.
- **R6** The fallback view works.
- **R7** Screenshots of a small and a large synthetic library are shown to the maintainer.

---

## G6: Passage retrieval for research

### Goal
Research receives the right passage and knows why. Fixes F5, F6.

### Implementation notes
- Split documents into passages of about 1,200 characters on headings and paragraphs. Extend `TextChunker` or wrap it; do not change its behaviour for `SummarizeService`. Keep the heading path and character range.
- Score passages, then group by document. A document's score combines its best passages, so long books do not win by length.
- For a long query document, build the query from its most distinctive passages and the user's question. The question weighs most.
- Select for relevance and variety, so one book does not fill the budget and near-duplicates appear once.
- Optionally add direct neighbours of strong hits, labelled as "connected to", not as matches.
- Every hit states title, project, heading, passage, score, shared terms, and origin.
- **Mark origin.** Separate original sources from model-made items (`Kind`, `CreatedBy`). On near-equal scores prefer the source. A summary must not look like independent confirmation of the text it came from.
- Keep `Query(...)` callable as today, and keep `FormatHitsMarkdown` within its character limit.

### Acceptance
- **R1** A fact deep inside a long document is found, and the excerpt contains it.
- **R2** Recall@5 and MRR beat both the baseline and G1.
- **R3** One document cannot fill the whole budget when others are relevant.
- **R4** A source and its summary are shown as related, not as two independent sources.
- **R5** Exclusions for attached projects and items still work.
- **R6** The character limit always holds.
- **R7** Research, Red-team, Discuss, Blog, and Cross-project transfer tests pass.

---

## G7: Analyze memory

### Goal
Show what the collection contains, and where research could go next.

### Implementation notes
Add **Analyze memory…** to the Memory window. It runs locally, without a model call.

| Section | Shows |
|---|---|
| Themes | Clusters with distinctive terms and central items |
| Bridges | Items or connections that join projects or clusters |
| Orphans | Items without a meaningful connection |
| Near-duplicates | Very similar items, side by side, with Hide as an option |
| Possible gaps | Themes that share terms but have no strong connection, phrased as a question |
| Source balance | Per theme: original sources against model-made items |
| Health | Skipped items, empty items, boilerplate-heavy imports, index size, last update |

- Every line selects its nodes on the map.
- State the method and its limits. A gap is a prompt for thought, not a finding.
- **Export report** creates Markdown. If it is saved to the library, hide it from memory by default, or memory starts citing its own analysis.
- **Discuss this theme** may pass selected items to an existing window. The model waits for Start.
- Allow the user to select nodes and use **Add to session** when the map was opened from Research or Blog, reusing `SessionSourceIngest.FromMemoryHit`.

### Acceptance
- **R1** Analysis makes no network or model call.
- **R2** Planted clusters, a bridge, an orphan, and a near-duplicate in a synthetic library are found.
- **R3** Nothing is hidden, merged, or deleted without a user action.
- **R4** A saved report does not appear in later queries.
- **R5** Results are stable for an unchanged library.
- **R6** Selected nodes arrive in the Research session as sources.

---

## G8: Documentation and release check

- Update `README.md`, `docs/LIMITATIONS.md`, and `docs/SMOKE-MULTI-SOURCE.md`. Merge with the maintainer's existing edits.
- LIMITATIONS states: local term matching, not understanding; the 3D map is a projection and the lines carry the similarity; Dutch and English texts connect only through shared words; hiding is not deleting; the trash keeps files until emptied.
- Add before and after numbers to `docs/MEMORY-BENCHMARKS.md`.
- Smoke test: migrate, rotate, inspect a connection, hide, restore, delete, restore, analyze, use in Research, and run offline.
- Check a published build, since the map depends on copied assets.

### Acceptance
- **R1** `dotnet test Folio.sln -c Release` is green.
- **R2** The smoke list passes on a **copy** of a real library, then on the real one after its backup exists.
- **R3** Every finding F1 to F11 is marked fixed, with the test that proves it.

---

## G9: Local multilingual embeddings (approved)

Approved by the maintainer on 2026-12-26. Start only after G8 is accepted, so term matching is the proven fallback.

**Why:** term matching cannot connect *vrede* with *peace*. In a mixed Dutch and English library those connections stay invisible, however good G1 to G7 are.

- Off by default, with a setting to turn it on. Use the existing `OllamaUrl`. No cloud service.
- Compare models on the evaluation set before choosing a default. Start with `bge-m3` (multilingual) and `nomic-embed-text` (already installed on the maintainer's machine, but mainly English, so do not assume it handles Dutch). Ask before pulling a model.
- `docs/ORCHESTRATOR-MODEL-PROVIDERS.md` plans an `OllamaClient` (P3) and changes to settings. If it has shipped, extend that client and its settings instead of adding a second one. Ollama can also offer cloud models; refuse those here.
- Embed passages in the background with progress and cancel. Embed only new or changed passages.
- Update `README.md` and `LIMITATIONS.md`: replace "No neural embedding retrieval" with what is now true, including that it is optional and local.
- Combine with term scores; do not replace them. Names, titles, and exact terms still matter.
- Store the model name and vector size with the vectors. Never mix models in one index.
- If Ollama is off, everything works as in G8.
- Label such edges "similar meaning", since they have no shared terms to show.

### Acceptance
- **R1** Dutch-to-English queries improve on an extended evaluation set, with no loss on the existing set.
- **R2** Without Ollama, results equal G8 and nothing waits for a timeout.
- **R3** Text goes only to the configured Ollama address.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: Folio (src/Folio.App), WPF .NET 9, no Docker
Findings to fix: <F numbers>
Out of scope: <milestone + global exclusions>
Safety: temporary library root only; never touch the user's library; backup before migration
Reuse: <existing classes from "Do not break">
Acceptance: <R1..Rn>
Prior: <what the previous milestone shipped>
Do not break: Research, Red-team, Discuss, Blog, Summarize, Library, quick notes, skill router, existing signatures
Return: files changed, tests added, measured numbers, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done

G0 to G9 are accepted, and a person can:

1. Rotate their memory in 3D and see why two items are connected
2. Hide or delete an item, and get it back
3. See themes, bridges, orphans, duplicates, and possible gaps
4. Start research and receive passages that fit the question, with their origin
5. Optionally connect Dutch and English texts by meaning, using a local model
6. Do all of this offline, without the window freezing, and without losing a single file
