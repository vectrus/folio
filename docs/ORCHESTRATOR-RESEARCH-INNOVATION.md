# Orchestrator prompt: Folio research for innovative output

**How to use:** Paste this entire document (or from “Parent agent instructions” downward) into a new Cursor Agent chat with the Folio workspace open. The parent agent owns sequencing. It must not skip phases or silently implement excluded items.

**Repo:** local clone of this repository (`mdreader` / Folio)  
**App:** WPF .NET 9 — `src/Folio.App`  
**Build / test:** `dotnet build Folio.sln -c Release` and `dotnet test Folio.sln -c Release`. This repo does not use Docker.

**Already built (do not break):** Markdown edit/preview, import, Combine, Convert, Settings (Model A/B), Research, Red-team, Summarize, library projects, geometric memory, global guidance, Folio skills, always-on `MORAL.md`.

Folio stays a program for **facts** and **open discussion**. Innovative output means a human-signed proposal that a later reader can defend: named gaps, tested hypotheses, and visible provenance. A person starts every model round. Model A and Model B wait for that start.

---

## Parent agent instructions

You are the **parent orchestrator**. Implement research-for-innovation **in phase order M1 → M7**. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (`dotnet test` plus the milestone checklist).
2. Advance only when every **Acceptance (R*)** for that milestone is met.
3. After each milestone, write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.
4. Never delete a database. Folio has none; still never wipe `%AppData%\Folio` or a custom library root.
5. Never commit API keys.
6. Keep Folio independent of Guidance. No Guidance MCP servers, company packs, or Cursor Team Rules.
7. Check existing methods before adding new ones. Reuse `ResearchWindow`, `RedTeamWindow`, `SessionAssistContext`, `PromptContextPacker`, `FolioSkillService`, `FolioSkillRouter`, and `GlobalGuidanceStore`.
8. `MORAL.md` stays on in every new research mode, including skill generation and synthesis.
9. A Folio skill cannot override the moral compass.
10. Clinical diagnosis and treatment advice stay out of scope.

### Model / work split (if using Task subagents)

| Work | Prefer |
|---|---|
| Architecture / phase plan | `architect` or strong reason model |
| Implementation | `coder` / Composer |
| Break / verify | `tester` |
| Go/no-go | `manager` or parent |

If Task/subagents are unavailable, do the work yourself in the same order.

### Product rules for every new mode

- The current document is primary. Library, geometric memory, and web snippets are support.
- Facts over fiction. Prefer `unknown` to invention. Do not invent URLs, papers, quotes, figures, or prior art.
- Keep competing interpretations and open questions visible.
- Label hypotheses as hypotheses.
- Notes record: models, Folio skill, moral included, and which research mode produced the text.
- Empty follow-up starts nothing. Reuse the existing refusal: `Type a research question or instruction first.`
- Capability gate still runs before AI work.
- Human review remains the last layer. Guidance is a compass, not a fuse.

### Current research stack (reuse this)

```
Document
  → Folio skill (stored match, or Model A generates after a human start; user may edit)
  → optional library / geometric memory / web / FOLIO.md + RULES.md
  → MORAL.md always
  → Start: Model A then Model B
  → human follow-up
  → notes tab / save to library
```

Seed skills today: `general-facts`, `philosophy`, `psychology`, `neuroscience`, `marketing-research`, `programming-technology`, `physics`.

Key files:

- `src/Folio.App/Ai/ResearchService.cs`
- `src/Folio.App/Ai/RedTeamService.cs`
- `src/Folio.App/Ai/FolioSkillService.cs`
- `src/Folio.App/Library/FolioSkillDefaults.cs`
- `src/Folio.App/Library/SessionAssistContext.cs`
- `src/Folio.App/ResearchWindow.xaml(.cs)`
- `src/Folio.App/RedTeamWindow.xaml(.cs)`
- `src/Folio.App/MainWindow.xaml(.cs)`

### Explicitly excluded unless a later milestone says otherwise

- Guidance product integration
- Clinical diagnosis or treatment advice
- OCR, new web providers, neural embeddings
- Models talking freely to each other without a human turn
- Silent research with no document and no question
- Publishing `docs/blog/ai-naast-de-mens.md` without the maintainer’s approval
- Dark patterns, hidden scoring of people, collecting personal data the task does not need

---

## Architecture target (all phases)

```
Constraint brief (human goal)
  → Research (existing)
  → Red-team (existing)
  → Gap map
  → Prior art
  → Contradiction hunt
  → Cross-project transfer
  → Hypothesis sheet
  → Synthesis draft
  → Human keeps, edits, or rejects notes
```

Each new mode is a Folio window or a clearly named Research mode. Dual-model: A produces, B verifies. Then the turn returns to the person.

Shared context packing stays: document > moral/guidance > library > memory > web.

---

## Milestone 1 — More seed skills

### Goal
Add seed Folio skills for subjects that often feed innovative work, in the same Markdown shape as the current seeds.

### Skills to add
- `history` — source criticism, primary vs secondary, dating, bias of the record
- `law-policy` — jurisdiction, what the text says, what is interpretation
- `economics` — incentives, what a number counts, measurement limits
- `design-hci` — user task, evidence from use, accessibility
- `education` — learning claim vs classroom evidence
- `earth-climate` — measurement, model, scenario
- `mathematics` — definition, proof sketch, counterexample

### Out of scope
Changing geometric-memory scoring except skill-match terms already used by the router.

### Implementation notes
- Extend `FolioSkillDefaults` (`SeedIds`, `AllSeeds`, `MarkdownFor`).
- `EnsureDefaults` writes a seed only when the file is missing. User edits stay.
- Subjects must be specific enough that the warehouse/logistics router test still needs generation.
- Update README, `docs/LIMITATIONS.md`, and the smoke checklist.

### Acceptance
- **R1** `dotnet test` succeeds.
- **R2** A fresh library writes the new seed files under `guidance/skills/`.
- **R3** Router tests: one strong match per new skill; unknown logistics text still needs generation.
- **R4** Existing philosophy / neuroscience / marketing / programming / physics matches still work.
- **R5** Each new skill contains When to use, Evidence standard, Method, Open discussion, Prompt, Red-team angle, and the MORAL.md reminder.

---

## Milestone 2 — Constraint brief and gap map

### Goal
Let a person state the research goal, then map what is known, weakly sourced, and still unasked.

### Out of scope
Automatic synthesis; hypothesis ranking as a decision.

### Implementation notes
- Add **File → Gap map…** or a Research mode named Gap map.
- Before Start, the window shows: document, Folio skill, optional constraint brief (purpose, users, limits, what “better” means).
- Model A produces: known facts, weak claims, missing evidence, unasked questions, candidate gaps.
- Model B checks overclaim and missed gaps.
- Notes can open as a tab and save to the library. Add `LibraryItemKind` / `LibraryCreatedBy` only if existing kinds cannot record this cleanly; if you add a kind, update save dialogs and `ProjectSessionStarter` without breaking Research/Red-team/Summarize.

### Acceptance
- **R1** Opening Gap map does not call a model.
- **R2** Start runs A then B, with skill + moral in the prompt.
- **R3** Empty follow-up starts nothing.
- **R4** Notes mention Folio skill, moral, and mode `Gap map`.
- **R5** Existing Research and Red-team still work.

### Tests
- Prompt builder includes gap sections, skill, and moral.
- Fake client: no call before Start; two calls for the opening round.

---

## Milestone 3 — Prior art and contradiction hunt

### Goal
Show what has already been tried, and collect claims that cannot all be true.

### Out of scope
Fetching full pages from web hits (snippets only, as today). Paywalled sources.

### Implementation notes
- **Prior art:** A lists earlier approaches found in the document, library, memory, and provided web snippets. Each item needs a source that was actually present. Unknown stays unknown.
- **Contradiction hunt:** A lists conflicting claims with locations. B checks whether the conflict is real or a wording difference.
- Both modes reuse skill, moral, library, memory, and optional web search.

### Acceptance
- **R1** Prior-art notes never cite a URL that was not in the provided web section, document, or library.
- **R2** Contradiction notes keep both sides visible.
- **R3** Moral stays in the prompt when the guidance checkbox is off.
- **R4** Build and tests green.

---

## Milestone 4 — Cross-project transfer

### Goal
Ask which idea from another Folio project could travel to the current document, and what would break if it did.

### Out of scope
Changing TF-IDF scoring, except using existing query results as context.

### Implementation notes
- Use `GeometricMemoryStore.Query` as today.
- Prompt must say neighbours are nearby, not proven.
- A proposes transfers: source project/item, idea, fit, risk, what to test.
- B attacks weak transfers and loose neighbours.
- If memory is off or empty, the mode still runs on the current document and says memory was empty.

### Acceptance
- **R1** Transfer notes name source project/item when memory hits exist.
- **R2** Loose neighbours are marked as loose.
- **R3** Existing geometric memory window still works.
- **R4** Tests cover empty memory and a fake neighbour.

---

## Milestone 5 — Hypothesis sheet

### Goal
Turn gaps and contradictions into 3–5 hypotheses a person can keep or kill.

### Out of scope
Declaring a winner. Ranking people. Hidden scores.

### Implementation notes
- Each hypothesis: statement, supporting facts, counter-evidence, cheapest next check, moral note if people are affected.
- A writes the sheet. B attacks the weakest hypothesis and any unmarked speculation.
- The human can follow up: keep, kill, or rewrite a hypothesis. Models wait for that message.

### Acceptance
- **R1** Output labels every hypothesis as a hypothesis.
- **R2** Each hypothesis has a next check.
- **R3** B’s pass is required before notes can be saved, matching Research.
- **R4** Tests assert hypothesis labels and moral in the prompt.

---

## Milestone 6 — Synthesis draft

### Goal
After research work, produce one Markdown proposal with provenance.

### Out of scope
Presenting the draft as a finished decision. Auto-publishing.

### Implementation notes
- Input: current document plus optional attached research / gap / hypothesis notes from the library or open tabs. Prefer focus items; do not dump a whole project.
- A writes: problem, constraints, facts used, gaps, chosen hypotheses, proposed next work, open questions, sources.
- B fact-checks and restores dropped uncertainty.
- The notes header lists models, skill, moral, and source item ids.
- Convert/Export on the notes tab must still work.

### Acceptance
- **R1** Synthesis refuses to start with no document and no human brief.
- **R2** Draft contains provenance and open questions.
- **R3** B verification runs.
- **R4** Existing Summarize still works and still includes moral.
- **R5** Human can save or discard; nothing is written to the library until Save.

---

## Milestone 7 — Docs, limitations, smoke

### Goal
Make the new research path usable and honest.

### Deliverables
- Update `README.md` with the new modes and seed skills.
- Update `docs/LIMITATIONS.md`: what each mode does, and that hypotheses are proposals.
- Extend `docs/SMOKE-MULTI-SOURCE.md` with gap map, prior art, transfer, hypothesis sheet, and synthesis.
- Keep the Dutch blog draft unpublished unless the maintainer asks.

### Acceptance
- **R1** README describes human Start, Folio skill, moral always on, and the new modes.
- **R2** LIMITATIONS states: no clinical diagnosis; no fabricated prior art; synthesis is a draft.
- **R3** Smoke checklist covers one happy path per new mode and the empty-follow-up refusal.
- **R4** `dotnet test Folio.sln -c Release` green.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: Folio (src/Folio.App)
Out of scope: <copy from milestone + global exclusions>
Human start: models wait for Start; empty follow-up starts nothing
Moral: MORAL.md always on; a skill cannot override it
Skill: reuse FolioSkillService / current skill UI
Acceptance: <R1..Rn>
Prior: <what previous milestone shipped>
Do not break: edit/preview, Research, Red-team, Summarize, library, memory, guidance, existing seed skills
Return: files changed, how to test, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done (whole program)

All of M1–M7 acceptance green. A person can:

1. Pick or edit a Folio skill, including the new seeds  
2. Run Research and Red-team as today  
3. Map gaps against a constraint brief  
4. Collect prior art and contradictions from real sources only  
5. Test cross-project transfers from geometric memory  
6. Keep or kill labelled hypotheses  
7. Produce a synthesis draft with provenance  

And every round still waits for a human start, keeps `MORAL.md` on, and leaves the last word to the person.
