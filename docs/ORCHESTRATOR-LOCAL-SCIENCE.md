# Orchestrator prompt: Folio local physics and math checks

**How to use:** Paste this entire document (or from "Parent agent instructions" downward) into a new Cursor Agent chat with the Folio workspace open. The parent agent owns sequencing. It must not skip phases or silently implement excluded items.

**Repo:** local clone of this repository (`mdreader` / Folio)
**App:** WPF .NET 9, `src/Folio.App`. This repo has no Docker or compose file and no database; do not add them.
**Test:** `dotnet test src/Folio.Tests/Folio.Tests.csproj -c Release --artifacts-path "$env:TEMP\folio-test"`. The separate output folder avoids file locks when Folio or a shell has the normal `bin` folder open.
**Baseline when this plan was written (27 December 2026, with uncommitted work in the tree):** a live run aborted after 261 passed and 1 failed (`AppSettingsProtectionTests.OpeningAndSavingSettingsWithoutChanges_KeepsEveryFieldIncludingOcr`, `LibraryRootPath` empty after a settings round-trip), then the test host crashed. An earlier plan on the same day recorded 340 passed. **S0 remeasures. Do not start S1 on a red or aborted suite without recording why.**

## Goal

When Folio is used for physics or mathematics, facts that a computer can check should be checked on this machine. Models should spend tokens on argument, evidence, and open questions.

1. **Keep a local science pack.** A bundled, offline catalogue of physical constants, SI units, common formulas, and mathematical identities, with provenance. Optional extra packs stay on disk after one install.
2. **Calculate locally.** Evaluate expressions, convert units, check dimensions, and compare a claimed number with a computed one. No model call.
3. **Check a selection.** Select a passage in a research document, notes, blog draft, or Research result pane, and run **Check science**. Opening the window starts nothing. The default check spends no tokens.
4. **Use the result in research and blog.** The local report can be saved as notes, inserted only after the human accepts it, or attached as a session source so Primary/Partner or Writer/Checker read the machine result instead of re-deriving it.

Folio stays a program for facts and open discussion. A local numerical check is evidence about a calculation or a named constant. It is not a proof, not a laboratory result, and not a substitute for `MORAL.md`.

---

## What is wrong today

Verified in code on 27 December 2026. Fix the causes.

| # | Finding | Where | Effect |
|---|---|---|---|
| F1 | Checking a selected passage always calls a model | `SelectionAssistAction` is only `Edit`, `Research`, `RedTeam`. `SelectionAssistService.ResearchAsync` completes through `CompleteAsync` | A claim such as "the speed of light is 3×10^8 m/s" spends tokens and can still be answered wrongly |
| F2 | The editor context menu and Edit menu offer only AI actions | `MarkdownTabView.xaml`, `MainWindow.xaml` | There is no local check from a selection |
| F3 | Folio has no science catalogue, unit table, or expression evaluator | `Folio.App.csproj` has no math or units package. No `Science/` folder | Constants, formulas, and arithmetic live only in a model's weights |
| F4 | The physics skill tells the model to check units and orders of magnitude. The mathematics skill says a numerical check is not a proof, and still expects the model to test claims | `FolioSkillDefaults.Physics`, `FolioSkillDefaults.Mathematics` | The method is right. The work is still a paid or local-LLM guess |
| F5 | Seed skills are written only when the file is missing | `FolioSkillStore.WriteIfMissing` | Changing seed text later does not update a skill the user already has. Do not overwrite user skills to paper over F4 |
| F6 | Research result panes can send a selection only to the chat box | `ResearchWindow.AddResultSelectionToChat` | Checking a Model A or Model B sentence about physics requires another model turn |
| F7 | Discuss **Quote selection** only prepares text for a later model question | `DiscussWindow` | A quoted calculation still waits for a model |
| F8 | Session sources are `File`, `Url`, `Library`, `Memory`, `Text` | `SessionSourceKind` | A local check report has no first-class place in Research or Blog. It can only be pasted as generic text, with no origin |
| F9 | Prompt packing priority has no slot for a local check | `PromptContextPacker`: document > guidance > session sources > library > memory > further reading > web | A later agent might bury a check under web snippets, or invent a new priority that starves the document |
| F10 | Web search already returns Wikipedia snippets | `WikipediaSearchClient` | A snippet is not a calculation. Research selection still forbids citing URLs that were not provided, and a model can still invent arithmetic |
| F11 | Selection research tells the model to rely on the document when web search was skipped, and to mark other knowledge as unverified | `SelectionAssistService.BuildResearchPrompt` | Correct caution. There is still no machine path that can verify the unverified numbers |

---

## Parent agent instructions

You are the **parent orchestrator**. Implement **in order S0 → S8**. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (`dotnet test` plus the milestone acceptance).
2. Advance only when every **Acceptance (R*)** is met.
3. Write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.

### Needed from the maintainer (ask at the start; only S8 extra-pack install waits for it)

- Whether an optional extra science pack may be downloaded later, and a size cap. Default if unanswered: ship only the bundled pack. Do not download.
- Whether local check reports may be saved into the real library. Default: tests use a temporary root; the human chooses Save in the app.
- Do not ask for API keys. This program needs none.

### Safety rules

- **Never delete a database or a library.** Never wipe `%AppData%\Folio`, `Documents\Folio\Library`, or a custom library root.
- Tests use a temporary library root and a temporary extra-pack folder. Never the user's library or `%AppData%\Folio`.
- Start from a new branch off the current working tree. Run `git status` first. If there are changes you did not make, including untracked plans in `docs/`, do not discard, stash, or commit them.
- Do not commit or push unless asked. Never commit API keys, library text, or downloaded extra packs.
- Do not add Docker, SQLite, a server process, or a cloud computer-algebra service.
- Do not call a model, a web search, or Wikipedia during **Check science**. The local path is offline.
- An extra pack is installed only after a click, to a folder the user can see, and only from a source named in this plan or approved by the maintainer.
- Never overwrite a user-edited Folio skill. Seed files stay `WriteIfMissing`.
- Never auto-replace the selected document text with a corrected number. The human accepts any insert.
- A failed check must never block Research, Blog, Discuss, Summarize, or Save.

### Do not break

- Check existing methods before adding new ones. Reuse `SessionSourceBag`, `SessionSourceIngest`, `PromptContextPacker`, `TextChunker`, `LibraryContentIdentity`, `LibraryRootLocks`, `SelectionAssistWindow` patterns, `MarkdownTabView` selection capture, and `AppSettings` isolation used by tests.
- Keep the public constructors of `SelectionAssistService`, `ResearchService`, `BlogPostService`, and `DiscussService` working. Add overloads or optional parameters.
- Existing selection actions stay: Edit, Research selection, Red-team selection. **Check science** is a new action beside them.
- `SelectionAssistService.RefuseIfNoSelection` stays the empty-selection refusal for editor selections.
- Research still waits for **Start**. Blog still waits for **Start blog draft**. Empty follow-up still starts nothing.
- `MORAL.md` stays on. Models wait for a human start. A Folio skill cannot override the moral compass.
- Context priority stays: document > guidance > session sources > library > memory > further reading > web. A local check report is a session source, so it sits with session sources. Do not insert a new packer tier unless S6 proves the report is dropped; if that happens, keep the report and record the measurement.
- Opening Research, Blog, Discuss, or Check science starts nothing.
- Geometric memory, library dedup, OCR, Convert, Combine, and Model A/B/C behaviour stay as they are.
- The mathematics skill keeps: a numerical check is not a proof.

### Work split (if using subagents)

| Work | Prefer |
|---|---|
| Pack schema, units, claim extraction, comparison rules | `architect` |
| Implementation | `coder` |
| Golden checks, parse failures, window tests | `tester` |
| Go/no-go | parent |

S1 (pack files) and S2 (calculator) can proceed in parallel after S0 freezes the data contract. S3 needs both. S4 to S6 are sequential because they share the report format and session-source kind. S7 is optional and starts only after S4 is accepted.

### Excluded

- Wolfram, Mathematica, MATLAB, Python, Sage, or any out-of-process CAS
- Cloud calculation APIs, live NIST queries, live Wikipedia lookups on the Check science path
- Symbolic proof, theorem proving, SMT, or "Folio proved this theorem"
- Full computer algebra: simplify, integrate, or solve arbitrary equations
- Chemistry structure search, material databases, and engineering CAD tables
- Shipping CRC Handbook, Wikipedia article text, or any copyrighted table
- Auto-correcting the document
- Running a model to extract claims when the local parser can say "not checkable"
- Changing geometric memory, embeddings, or the skill router, except to leave them alone
- More than three model slots, new providers, or UI redesign work from other plans

`docs/ORCHESTRATOR-MODEL-PROVIDERS.md`, `docs/ORCHESTRATOR-GEOMETRIC-MEMORY.md`, and `docs/ORCHESTRATOR-UI-REDESIGN.md` also edit Research, Blog, Settings, Main window, and selection. Do not run those plans in the same working tree at the same time as this one.

---

## Target architecture

```
Bundled science pack (JSON, offline, versioned)
  + optional extra pack on disk
        → ScienceCatalog.Search / Lookup
Local expression + units engine
        → ScienceCalculator.Evaluate / Convert / Dimensions
Selected text or whole document
        → ScienceClaimExtractor (no model)
        → ScienceCheckService
              matches claims to catalog + calculator
              writes ScienceCheckReport (Markdown)
                    → Check science window (human reads)
                    → optional notes tab
                    → optional insert, only after accept
                    → SessionSourceKind.LocalCheck in Research / Blog
                          → PromptContextPacker as session sources
                          → models told to prefer the local report for numbers,
                            units, and named constants
```

### Decisions already made

| Decision | Choice | Why |
|---|---|---|
| Default check | Local, no model, no network | The maintainer asked to keep scientific checking in the app and to spare tokens |
| What "large database" means in S1 | A bundled general pack: CODATA-style constants, SI units and prefixes, textbook formulas across mechanics, EM, thermodynamics, waves, quantum and relativity at survey level, and school-to-undergraduate math identities | Folio can ship facts it can attribute. It cannot ship a commercial handbook |
| Extra pack | Optional, later, local files after one install. Prefer Wikidata CC0 structured facts for physics and math entities, stored and indexed on disk | Size and licence. Ask the maintainer before any download |
| Catalogue format | Versioned JSON under `src/Folio.App/Science/pack/` copied to output, plus `ScienceCatalog` loader | Readable, diffable, no database |
| Calculator | In-process C#. Prefer a small SI engine written for Folio. Add `UnitsNet` only if S0 confirms it is MIT, offline, and works on `net9.0-windows` | One less moving part if the needed units are few; a known library if the table would otherwise sprawl |
| Expression scope | Numbers, `+ - * / ^`, parentheses, `sqrt`, `sin`/`cos`/`tan` in radians, `ln`/`log`/`exp`, `pi`, `e`, named constants from the pack, and unit suffixes | Enough to check research prose. Not a CAS |
| Claim extraction | Deterministic parser over the selection. If a sentence has no number, unit, named constant, or simple equation, mark it **not checked locally** | A model extract would spend the tokens this plan exists to save |
| Comparison | Match claimed value to computed or catalog value using the claimed significant figures, after unit conversion. Dimension mismatch is a fail. Unparsed is not a fail | "About 3×10^8 m/s" should agree with `c`. A claim that `2 kg × 3 m/s² = 8 N` must disagree, and the report must show the local result `6 N` |
| Report origin | Every local report states pack version, engine, "0 model tokens", and "a numerical check is not a proof" | Research and blog must not treat the report as a paper |
| AI after a local check | Hidden until S4 works. Then a button **Research the unchecked claims…** may open the existing selection Research flow with the local report attached. Default off | Qualitative physics still needs sources. Arithmetic does not |
| Settings | No new API key. Optional extra-pack path may live in Settings in S8 only | Keep S1–S7 independent of the settings migration in the providers plan |

### What the bundled pack must contain in S1

Minimum coverage, all with `id`, `name`, `aliases`, `value` or `statement`, `unit` where relevant, `source`, `sourceUrl` or bibliographic note, and `retrieved` date:

| Kind | Minimum |
|---|---|
| Constants | `c`, `h`, `ħ`, `e`, `k`, `N_A`, `G`, `g` standard, `ε0`, `μ0`, `m_e`, `m_p`, `R`, Stefan–Boltzmann, fine-structure `α`, Bohr radius, plus the CODATA set needed for those |
| Units | SI base and common derived units (`N`, `J`, `W`, `Pa`, `C`, `V`, `T`, `Hz`, `eV`), prefixes, and conversions the calculator accepts (`km/h` ↔ `m/s`, `°C` ↔ `K`, `eV` ↔ `J`) |
| Physics formulas | At least 40 named formulas, each with symbols, SI form, and regime note. Include `F = ma`, `E_k = ½mv²`, `p = mv`, `V = IR`, `E = mc²` rest energy, photon `E = hf`, ideal gas `PV = nRT`, wave `v = fλ`, Coulomb, Newtonian gravity |
| Math identities | At least 30: quadratic formula, binomial square, laws of exponents and logs, Pythagoras, circle area and circumference, derivative and integral of `x^n`, `sin`/`cos` basics, Euler identity stated as an identity, sum of arithmetic and geometric series |

Pack files are data. Do not generate them with a model at app startup.

### Report shape (stable from S3)

```markdown
# Local science check

- Document: …
- Selection or scope: …
- Pack: folio-science-pack <version>
- Engine: local
- Model tokens: 0
- Limit: a numerical check is not a proof, and a catalog value is not a measurement in this document

## Checked

| Claim | Local result | Status |
| … | … | agrees / disagrees / unit mismatch / rounded agreement |

## Lookups

- speed of light: 299792458 m/s (exact, SI). Source: …

## Not checked locally

- Qualitative or historical sentences, missing numbers, or parser limits. These stay for the human, or for Research if the human asks.
```

Statuses are only: `agrees`, `rounded agreement`, `disagrees`, `unit mismatch`, `unknown constant or formula`, `not checked locally`. Never `proved`.

### Comparison rules

- Convert both sides to SI before comparing.
- `rounded agreement` if the values match at the precision written in the claim (`3×10^8` has one significant figure in the mantissa's shown form; document the rule in code comments and tests).
- Exact SI definitions (`c = 299792458 m/s`) `agrees` with a claim that states that exact value.
- If the claim has no unit and the catalog value has a unit, status is `not checked locally` unless the surrounding sentence names the unit.
- Division by zero, unknown names, and parse errors become `not checked locally` with the reason. They do not throw into the UI.

### Performance budgets

Release build. Targets, not measurements; S0 records a cold start of the current app, S1 measures pack load.

| Operation | Budget |
|---|---|
| Load bundled pack | under 200 ms after first process start; cache afterwards |
| Check a selection of up to 4,000 characters | under 100 ms, offline |
| Scan a 50,000-character document | under 1 s, offline |
| Extra pack search, if installed | under 300 ms for a 20-hit lookup |

If a budget is missed, report the number. Do not hide it.

---

## S0: Baseline, contract, and isolation

### Goal
Know the tree, freeze the data contract, and keep tests off the real library.

### Implementation notes
- Record `git status`, branch, and a full `dotnet test` with `--artifacts-path`. If the suite is red, record the failing tests. Fix only a failure that this plan's later tests cannot run without; otherwise leave unrelated failures listed.
- Write `docs/SCIENCE-CHECK-CONTRACT.md` with the JSON schema, report shape, status list, and comparison rules above.
- Confirm whether `UnitsNet` (or another MIT units library) is acceptable. Record the choice in the contract. Do not add the package until S2.
- Tests that will load the pack must copy it from a test fixture or from the app output, never from the user profile.

### Acceptance
- **R1** Baseline test counts are written into the S0 status, including any abort or failure.
- **R2** The contract file exists and matches this plan, or lists every deliberate difference.
- **R3** No product UI change in S0.

---

## S1: Local science pack

### Goal
Folio can look up a constant, unit, formula, or identity without a model or a network.

### Implementation notes
- Add the bundled pack and `ScienceCatalog`.
- Search is local term and alias match (`c`, `speed of light`, `lichtsnelheid` as an alias if included). This is lookup, not geometric memory. Do not reuse `GeometricMemoryStore` for the pack.
- Show provenance on every hit.
- Missing pack file: Check science later refuses with a clear reason. The rest of Folio still opens.
- Add tests for load, alias lookup, unknown name, and a corrupt file.

### Acceptance
- **R1** Lookup of `c`, `Planck constant`, and `F = ma` returns the packed values and sources, offline.
- **R2** An unknown name returns no hit, not a guessed value.
- **R3** Pack load stays inside the S1 budget, or the miss is reported.
- **R4** Existing tests still pass, aside from failures already recorded in S0.

---

## S2: Local calculator and units

### Goal
Folio can evaluate a numeric expression with units and say whether two quantities are the same kind.

### Implementation notes
- Implement `ScienceCalculator` with the expression scope in the contract.
- Dimensional analysis uses the pack unit table.
- Named constants resolve through `ScienceCatalog`.
- No UI in S2 except what tests need.
- Golden tests: `2 kg * 3 m/s^2 = 6 N`; `1 km/h` to `m/s`; `E = m c^2` for a stated mass; dimension fail for `3 m + 3 s`; unknown identifier.

### Acceptance
- **R1** The golden tests pass.
- **R2** A unit mismatch is reported as a dimension error, not as a bare number.
- **R3** Calculator code makes no HTTP call and no AI client call. A test proves that by construction or by a fake that fails if invoked.

---

## S3: Claim extraction and check service

### Goal
A passage becomes a `ScienceCheckReport` without a model.

### Implementation notes
- `ScienceClaimExtractor` finds candidate claims in Markdown and plain text: equations, `number + unit`, named constants, and `X = Y` comparisons.
- `ScienceCheckService.Check(text)` returns the report Markdown and a structured result for tests.
- Whole-document scan uses the same service. Cap work; if the document is huge, check in chunks and say so in the report.
- Sentences with no checkable content go to **Not checked locally**. Do not send them to a model.
- Tests use fixed passages, including a true claim, a false calculation, a rounded `c`, a unit mismatch, Dutch or English prose around a number, and a qualitative sentence.

### Acceptance
- **R1** `"2 kg * 3 m/s^2 = 8 N"` is `disagrees`, and the local result shows `6 N`.
- **R2** `"the speed of light is 3e8 m/s"` is `rounded agreement` or `agrees` according to the written precision rule.
- **R3** `"Newton was born in 1643"` is `not checked locally`.
- **R4** The service makes no model or network call.
- **R5** Report Markdown contains pack version, `Model tokens: 0`, and the proof limitation sentence.

---

## S4: Check science from a document selection

### Goal
Select text in the editor, run a local check, and keep the document unchanged until the human acts.

### Implementation notes
- Add **Check science…** to the editor context menu and to **Edit**. Suggested shortcut: `Ctrl+Shift+K` if free; otherwise document the shortcut used.
- Empty selection uses the existing refusal pattern: select text first.
- New window, not a tab inside **Edit selection with AI**. Title: `Check science`. Show original selection, local report, and status. Opening the window runs the local check at once, because the check spends no tokens and makes no network call. It still must not edit the document.
- Buttons: **Copy report**, **Open as notes tab**, **Close**. **Insert report after selection** is allowed only after a confirm, and must be undoable with Ctrl+Z through the existing editor replacement path if that path can insert without going through the AI accept flow. If it cannot, ship notes-tab only and record that.
- No model picker. No web-search checkbox.
- If the pack is missing, show the reason and Close.

### Acceptance
- **R1** Check science on a false calculation shows `disagrees` and does not change the tab.
- **R2** No AI client is constructed. A test or a window load hook proves it.
- **R3** Edit selection, Research selection, and Red-team selection still open as today.
- **R4** Notes tab, if used, contains the report and does not overwrite the source tab.

---

## S5: Check selections in Research, Discuss, and Blog drafts

### Goal
A physics or math sentence in a Research result, a Discuss quote, or a blog draft can be checked locally too.

### Implementation notes
- Research Model A and Model B result panes: add **Check science** beside **Add selection to chat**. Empty selection keeps the existing "select first" status style.
- Discuss: **Check science** on the current quote or editor selection. It does not send.
- If a blog draft is already a workspace tab, S4 covers it. If the Blog window shows the draft in its own box, add the same local check on the selected draft text.
- Reuse `ScienceCheckService`. Do not open `SelectionAssistWindow` for this action.
- Checking a model result does not start Ask A / Ask B.

### Acceptance
- **R1** A selected false calculation in a Research result pane produces a local report and does not call a model.
- **R2** Discuss quote check does not enable a hidden send.
- **R3** Add selection to chat still works.
- **R4** Blog draft check, where the draft is selectable, stays local.

---

## S6: Attach local checks to Research and Blog

### Goal
A research round or blog draft can read the local report as a source, so models do not spend tokens redoing arithmetic.

### Implementation notes
- Add `SessionSourceKind.LocalCheck`. `DisplayLabel` shows `local check`. Dedup by content identity, as other sources do.
- Research and Blog get **Check science…**. The human chooses **Selection** (if the main window has one) or **Current document**. The report is shown, then **Add as session source** is explicit. Do not attach silently.
- Optional checkbox, default on, only when a local-check source is already attached: the packed prompt includes one instruction: prefer the local science check for numbers, units, and named constants; do not recompute those values; qualitative claims still need sources; a numerical check is not a proof.
- Put that instruction in `ResearchService` and `BlogPostService` only when such a source is present. Do not rewrite seed skills (F5).
- `PromptContextPacker` keeps session-source priority. Measure whether a long pack drops the report; if it does, keep the report by shrinking web first, which the packer already does, and record the character counts.
- Save to library may store the report with the other sources, as Research already stores used sources. Continue previous research should restore a saved local-check source if the dossier stores session sources today. If dossiers do not store raw session sources, do not invent a new dossier format in this milestone; document the limit.

### Acceptance
- **R1** Adding a local check as a session source lists it as `local check` and a later packed prompt contains the report.
- **R2** Start research round and Start blog draft still wait for the human. Opening the windows starts nothing.
- **R3** With no local-check source, prompts stay as they are today, aside from unrelated uncommitted work already in the tree.
- **R4** Models are not called by **Check science…** in Research or Blog.
- **R5** Existing session-source add/remove tests still pass.

---

## S7: Optional research of unchecked claims

### Goal
After a local check, the human may send only the leftover claims to the existing Research selection flow.

Start S7 only after S4 is accepted. If time is short, skip S7 and record it as excluded.

### Implementation notes
- On the Check science window, **Research the unchecked claims…** is disabled when every claim was checked locally, and enabled when the report has **Not checked locally** lines.
- The button opens the existing selection Research path. It does not auto-start. Web search stays under the human's existing checkbox.
- Pass the local report into that research as provided context if `SelectionAssistService` can take extra context without breaking current tests. If it cannot, attach the report in the research question text the human can edit.
- The human still accepts any later rewrite.

### Acceptance
- **R1** The button does nothing until pressed, and Research still waits for the human's Research click.
- **R2** A fully numeric selection leaves the button disabled.
- **R3** Existing selection Research tests pass.

---

## S8: Extra pack, documentation, and release check

### Goal
Document the local path, state its limits, and optionally install a larger on-disk pack.

### Implementation notes
- Update `README.md`, `docs/LIMITATIONS.md`, and `docs/SMOKE-MULTI-SOURCE.md`. Merge with edits already in the tree.
- LIMITATIONS must say: local check covers numbers, units, named constants, and packed formulas; it does not prove theorems; it does not read papers; unchecked qualitative claims stay unchecked; extra packs are optional and local; Check science spends no model tokens.
- README: how to Check science from a selection, and how to add the report to Research or Blog.
- Smoke rows: false calculation in a document; rounded `c`; qualitative sentence; attach to Research without Start; Blog attach; offline with network disabled if the maintainer can do that.
- Extra pack: only if the maintainer approved a download and a size cap. Install under a folder such as `%AppData%\Folio\Science\extra\` or a path in Settings. Index locally. Lookup order: bundled pack first, then extra pack, and say which pack answered. If not approved, document how a later pack would plug in, and ship without it.
- Do not change the real `%AppData%\Folio` except through the running app after the maintainer asks.

### Acceptance
- **R1** All tests that S0 recorded as passing still pass, plus the new science tests. Unrelated S0 failures are listed, not silently ignored.
- **R2** Every finding F1 to F11 is marked fixed or explicitly deferred, with the test or doc that covers it.
- **R3** LIMITATIONS and README match the shipped behaviour.
- **R4** Check science works with the network disabled.
- **R5** If an extra pack shipped, removing or not installing it leaves the bundled pack working.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: Folio (src/Folio.App), WPF .NET 9, no Docker, no database
Findings to fix: <F numbers>
Out of scope: <milestone + global exclusions>
Safety: temporary library root only; never touch the user's library or %AppData%\Folio;
        no model call and no network on the Check science path; never overwrite user skills;
        never auto-replace document text
Reuse: SessionSourceBag, SessionSourceIngest, PromptContextPacker, MarkdownTabView selection,
       existing Research/Blog/Discuss windows, AppSettings test isolation
Acceptance: <R1..Rn>
Prior: <what the previous milestone shipped>
Do not break: Research, Red-team, Discuss, Blog, Summarize, Combine, Edit selection,
              Research selection, Red-team selection, skills, OCR, library, memory,
              existing signatures
Return: files changed, tests added, measured numbers, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done

S0 to S6 and S8 are accepted (S7 if it was started), and a person can:

1. Select a physics or math sentence in a research document and run **Check science** with the network off and with no model configured
2. See a false calculation marked `disagrees`, with the local result and units
3. See a qualitative sentence marked `not checked locally`
4. Open that report as notes, without the source text changing unless they chose to insert
5. Check a selected sentence in a Research result pane the same way
6. Add the local report to a Research or Blog session as a `local check` source, then Start as usual
7. Read in the report that no model tokens were spent, and that a numerical check is not a proof
8. Keep using Edit, Research, and Red-team selection as before
