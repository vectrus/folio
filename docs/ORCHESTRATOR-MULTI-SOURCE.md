# Orchestrator prompt: Folio multi-source ingest

**How to use:** Paste this entire document (or from “Parent agent instructions” downward) into a new Cursor Agent chat with the `Folio` workspace open. The parent agent owns sequencing; it must not skip phases or silently implement excluded items.

**Repo:** `https://github.com/vectrus/folio` (local clone of this repository)  
**App:** WPF .NET 9 — `src/Folio.App`  
**Already built (do not break):** Markdown edit/preview, Combine (.md), Convert (Pandoc/Edge), Settings (dual API keys, Model A/B, token limits), Red-team, Research (MD-only input today).

---

## Parent agent instructions

You are the **parent orchestrator**. Implement multi-source ingest and summarize **in phase order M1 → M5**. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (automated where possible + manual checklist).
2. Advance only when every **Acceptance (R*)** for that milestone is met.
3. After each milestone, write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.
4. Prefer `docker compose` only if this repo already uses it (it currently does not — use `dotnet build` / `dotnet run`).
5. Never delete databases (N/A here). Never commit API keys.
6. OCR is **out of scope unless** it ships inside the app installer/deps **or** you document a one-page, copy-paste Windows install that a non-dev can follow. If neither is true: **exclude OCR**, detect image-only PDFs, and show a clear message.

### Model / work split (if using Task subagents)

| Work | Prefer |
|---|---|
| Architecture / phase plan | `architect` or strong reason model |
| Implementation | `coder` / Composer |
| Break / verify | `tester` |
| Go/no-go | `manager` or parent |

If Task/subagents are unavailable, do the work yourself in the same order.

### Global capability gate (required everywhere)

Before processing a source, run a **capability check** and surface the result in UI (and tests). Never start a long AI job on a source that failed the gate.

| Source | Capable if | If not capable |
|---|---|---|
| `.md` / `.markdown` | Existing text/binary sniff passes | Error (existing behavior) |
| `.docx` | File opens; text extract returns non-empty (or Pandoc converts) | Clear error: unsupported/corrupt/empty |
| `.pdf` (text layer) | Extractor returns usable text above a minimum length | If empty/near-empty → treat as **image-only / no text layer**; **do not OCR** unless OCR exception below is met |
| `.pdf` (image-only) | Only if OCR exception is active | Message: no text layer; OCR not available (link to docs if instructions exist) |
| `http(s)` URL (non-YouTube) | GET succeeds; content-type HTML or text; extract non-empty main text | Message: fetch failed / blocked / empty / binary unsupported |
| YouTube URL | URL parses as YouTube **and** a transcript/captions source is obtainable | Message: no transcript/captions available — research/summarize blocked for this URL |
| Other video hosts | Default **unsupported** in v1 | Message: unsupported host |

**OCR exception (only path to enable OCR):**

- Bundle a NuGet/native OCR dependency that installs with the app **without** a separate wizard, **or**
- Provide `docs/OCR-SETUP.md` with ≤10 steps, Windows-focused, verified once by the agent.

If neither: keep OCR disabled; tests must assert image-only PDFs get the friendly refusal (not a crash, not silent empty research).

### Explicitly excluded (v1 unless a later milestone says otherwise)

- OCR by default / requiring manual Tesseract path hunting with no docs  
- Authenticated / paywalled URLs  
- Browser automation to “watch” YouTube audio without captions  
- Perfect visual layout merge of PDF+DOCX (content merge only)  
- Playlist / channel bulk YouTube ingest  
- Scanned multipage OCR batch jobs  
- pdfserver / Blaeu remote PDF (still deferred)  

Each exclusion must appear in user-facing copy **or** `docs/LIMITATIONS.md` and have at least one automated or scripted negative test where feasible.

---

## Architecture target (all phases)

```
Sources (md|docx|pdf|url|youtube)
  → CapabilityGate
  → Normalize to Markdown/plain text (workspace tab)
  → Actions: Combine | Research | Red-team | Summarize | Convert/Export
```

Reuse existing: `AppSettings` limits, Model A/B, Research/RedTeam windows, Pandoc convert, Combine dialog (extend file filters).

---

## Milestone 1 — Ingest PDF + DOCX → workspace tab

### Goal
Open or import `.pdf` / `.docx` into an editable Markdown (or plain-text) tab so Research / Red-team / Summarize / Export can run.

### Out of scope
OCR; combine; URL/YouTube; summarize UI.

### Implementation notes
- Prefer Pandoc for `docx → markdown` when Pandoc is available; otherwise Open XML text extract → Markdown-ish plain text.
- PDF: text extract library (e.g. PdfPig) — text layer only.
- Menu: File → Open already filters MD; extend filters **or** add “Import document…” — keep MD open path working.
- CapabilityGate on import; show why a PDF failed (no text layer).

### Acceptance
- **R1** `dotnet build` succeeds.  
- **R2** Sample `.docx` with text opens to a tab with visible content.  
- **R3** Sample text-layer `.pdf` opens to a tab with visible content.  
- **R4** Image-only / empty-text PDF: clear refusal, no crash (OCR excluded).  
- **R5** Existing `.md` open/edit/preview still works.  
- **R6** Research/Red-team can be started on an imported DOCX/PDF tab (same as MD).

### Tests
- Unit/integration: extractor returns text for fixture docx/pdf.  
- Negative: empty PDF fixture → capability failure message (assert string or result type).

---

## Milestone 2 — Mixed combine (md + pdf + docx)

### Goal
Combine dialog accepts ordered `.md` / `.markdown` / `.docx` / `.pdf`; normalizes each; emits one Markdown tab; optional AI coherence (Model A) unchanged in spirit.

### Out of scope
URL/YouTube in combine; OCR; preserving PDF page layout.

### Implementation notes
- Extend `CombineDialog` filters + `MarkdownCombiner` (or `DocumentCombiner`) to call ingest pipeline per path.  
- Skip/fail individual files with per-file errors without wiping the whole job when possible.  
- CapabilityGate per file before AI.

### Acceptance
- **R1** Combine md+docx → untitled tab contains both sections.  
- **R2** Combine md+text-pdf → both sections present.  
- **R3** Combine including image-only PDF → that file rejected with message; others can still combine **or** whole job aborts with explicit reason (pick one UX and document it).  
- **R4** Optional AI coherence still respects Settings token limits / continuations.  
- **R5** Build green; MD-only combine regression OK.

### Tests
- Combiner with temp fixtures (md+docx).  
- Negative fixture for no-text PDF.

---

## Milestone 3 — URL + YouTube ingest (research/summarize input)

### Goal
Add source type URL; support general HTML pages and YouTube **when capable**.

### Out of scope
Logged-in pages; non-YouTube video sites (unless trivial and tested); downloading video files; OCR.

### Implementation notes
- UI: “Add URL…” on Research (and later Summarize); optional File → Import from URL.  
- **YouTube capability check (mandatory):**  
  1. Parse host (`youtube.com` / `youtu.be`).  
  2. Resolve video id.  
  3. Attempt transcript/captions fetch.  
  4. If none → **block** with: “This YouTube URL has no accessible captions/transcript; cannot research it.”  
- Non-YouTube: fetch HTML, strip to main text; respect size limits from Settings.  
- Store provenance in tab (title + source URL) for notes headers.

### Acceptance
- **R1** Public HTML URL with article text → tab/research input populated.  
- **R2** YouTube URL **with** captions → transcript text available to Research.  
- **R3** YouTube URL **without** captions (or failed fetch) → capability failure, no silent empty research.  
- **R4** Unsupported host (e.g. random video site) → unsupported message.  
- **R5** Build green; no secrets in logs.

### Tests
- Parser tests for YouTube id extraction.  
- Mock/stub capability: captions present vs absent.  
- Optional live test behind explicit flag (do not fail CI on network flake).

---

## Milestone 4 — Summarize action (file or URL)

### Goal
File → **Summarize…** (and/or from Research window): produce a structured short Markdown summary of a large source (tab contents, file, or URL already gated).

### Out of scope
Multi-document summarize batch; OCR; pdfserver.

### Implementation notes
- Use Model A (and optionally Model B as verifier, mirroring Research — product choice: **A summarizes, B fact-checks summary** is preferred for consistency).  
- If input > Settings max input chars: **chunked map-reduce** summarize (required), not a hard refuse-only.  
- Output: untitled MD tab; user can Convert to docx/pdf.  
- CapabilityGate before AI.

### Acceptance
- **R1** Summarize current MD tab → notes tab with summary sections.  
- **R2** Summarize imported PDF/DOCX tab works.  
- **R3** Summarize capable URL/YouTube works.  
- **R4** Oversized input triggers chunking (assert more than one model call in debug/test double, or log), final summary still produced.  
- **R5** Incapable YouTube still blocked before AI spend.  
- **R6** Build green.

### Tests
- Fake `IAiClient` counting calls for chunked path.  
- End-to-end smoke on small fixture.

---

## Milestone 5 — Docs, limitations matrix, polish

### Goal
User-facing limitations + capability matrix; OCR decision recorded; smoke checklist.

### Deliverables
- `docs/LIMITATIONS.md` — every exclusion from this prompt, plus OCR status.  
- If OCR enabled: `docs/OCR-SETUP.md` **or** note “bundled with app”.  
- If OCR disabled: explicit “we do not OCR; text-layer PDFs only.”  
- Update Settings help text if new source types need keys/limits.  
- Manual smoke checklist in `docs/SMOKE-MULTI-SOURCE.md`.

### Acceptance
- **R1** LIMITATIONS lists YouTube-without-captions, image-only PDF, paywalled URL, layout loss on combine.  
- **R2** SMOKE checklist covers M1–M4 happy paths + the two negative paths (no-captions YT, image PDF).  
- **R3** Build green.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: C:\Users\juliu\Documents\projects\Folio (Folio.App)
Out of scope: <copy from milestone + global exclusions>
CapabilityGate: must check before AI; YouTube requires captions/transcript
OCR: disabled unless bundled or OCR-SETUP.md is written and verified
Acceptance: <R1..Rn>
Prior: <what previous milestone shipped>
Do not break: MD edit/preview, Settings keys/limits, Convert, Red-team, Research
Return: files changed, how to test, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done (whole program)

All of M1–M5 acceptance green. User can:

1. Open MD/DOCX/text-PDF  
2. Combine mixed local docs (with clear rejects)  
3. Research from file or capable URL/YouTube  
4. Summarize large file/URL with chunking  
5. Export via existing Convert  

And always sees a **capability reason** when YouTube/PDF/URL cannot be used—not an empty or truncated silent failure.
