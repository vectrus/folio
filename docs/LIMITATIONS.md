# Folio multi-source ingest — limitations

This document records what multi-source ingest supports in v1 and what is explicitly excluded. Related: [SMOKE-MULTI-SOURCE.md](SMOKE-MULTI-SOURCE.md), [ORCHESTRATOR-MULTI-SOURCE.md](ORCHESTRATOR-MULTI-SOURCE.md), [ORCHESTRATOR-RESEARCH-INNOVATION.md](ORCHESTRATOR-RESEARCH-INNOVATION.md).

## Supported (v1)

| Source / action | Behaviour |
|---|---|
| Markdown (`.md` / `.markdown`) | Open, edit, preview as before |
| Word (`.docx`) | Import/open → editable Markdown/plain text tab (Pandoc when available, otherwise Open XML extract) |
| PDF with text layer | Import/open → extracted text as a workspace tab |
| Public HTML URL | Fetch main text → tab / Research / Summarize input |
| YouTube **with** accessible captions/transcript | Transcript → tab / Research / Summarize |
| Combine (local) | Ordered merge of `.md` + `.docx` + text-layer `.pdf` into one Markdown tab |
| Research / Red-team / innovation modes | Run on imported tabs (same as MD) when the source passed the capability gate. Modes: Research, Red-team, Gap map, Prior art, Contradiction hunt, Cross-project transfer, Hypothesis sheet, Synthesis draft. A Folio skill is chosen or generated first; you can edit it before Start. Optional **local library** attach and optional **Tavily / Brave** web search. `MORAL.md` stays on. Hypotheses are proposals. Synthesis is a draft |
| Library (projects) | Filesystem library of Markdown copies grouped into projects; default `%AppData%\Folio\Library` or a custom root in Settings. Each project can **link a working folder** (e.g. under Documents). `agent.json` + `provenance.jsonl` sync there for token-efficient agent handoff. Save / Save As can register new files into a project |
| Geometric memory | Local TF-IDF term-space across all projects. Nearby notes can be attached to Research, Red-team, the innovation modes, and Discuss. Neighbours are nearby, not proven. This is not a neural embedding API |
| Global guidance | Shared `guidance/FOLIO.md`, `RULES.md`, and `MORAL.md`. Compass for Research, Red-team, the innovation modes, and Discuss. `MORAL.md` also stays on for Summarize. Not a hard fuse |
| Folio skills | Markdown methods under `guidance/skills/`, including seeds for philosophy, psychology, neuroscience, marketing research, programming/technology, physics, history, law/policy, economics, design/HCI, education, earth/climate, and mathematics. Router reuses a strong subject match; otherwise Model A writes a skill after a human start. User can edit before the round. Clinical diagnosis is out of scope |
| Summarize | Model A summarizes; Model B fact-checks. Inputs larger than **Max input characters** use **chunked map-reduce**. Moral compass is attached. Can save notes to a library project |
| Discuss | Human-started chat about the current tab, another open tab, research notes, an ingested document, or a library item. Model A, Model B, or both answer only after a typed question. `MORAL.md` stays on. The document stays editable. Opening Discuss does not call a model |
| Convert / Export | Existing Pandoc/Edge convert still works on summary notes and other MD tabs |

Before ingest or AI work, **CapabilityGate** checks the source. If it cannot be used, the UI shows a clear reason (never a silent empty tab or silent AI run).

## OCR status

**OCR is disabled.** Folio does not bundle OCR, does not ship `OCR-SETUP.md`, and does not call external OCR tools.

- Only PDFs with a usable **text layer** can be imported.
- Image-only or empty-text PDFs are refused with a message that OCR is not available.
- There is no path in v1 to enable OCR without a future product change.

## Explicit exclusions (v1)

Every item below is out of scope unless a later release says otherwise.

| Exclusion | What you see / what happens |
|---|---|
| **OCR disabled** | Text-layer PDFs only; image-only PDFs get a clear refusal (see OCR status above) |
| **YouTube without accessible captions/transcript** | Blocked; research/summarize/import does not proceed. Message includes that captions/transcript are required |
| **Authenticated / paywalled URLs** | Not supported. Public HTML/text only; login walls and paywalled content are not fetched as a signed-in user |
| **Non-YouTube video hosts** | Unsupported in v1 (e.g. Vimeo and similar). Clear “unsupported host” message |
| **No browser automation for YouTube** | Folio does not drive a browser to “watch” or capture audio when captions are missing |
| **Combine is content merge only** | Combined output is Markdown text sections — **not** a perfect visual layout of PDF + DOCX pages |
| **No playlist / channel bulk YouTube ingest** | Single video URLs only |
| **No scanned multipage OCR batch jobs** | Scanned PDFs are not OCR’d in batch or one-off |
| **pdfserver / Blaeu remote PDF** | Still deferred; not part of this app’s ingest path |
| **CapabilityGate reasons** | When a source cannot be used, the user always sees a reason (PDF no text layer, no captions, unsupported host, fetch failure, etc.) |
| **Library stores Markdown copies** | Not live links to original files; PDF/DOCX are normalized then stored as Markdown |
| **Web search is snippets only** | Tavily/Brave return titles/URLs/snippets — Folio does not auto-fetch full pages from hit URLs (use Import from URL for that) |
| **No neural embedding retrieval** | Geometric memory uses local TF-IDF geometry. Library attach remains plain-text concatenation truncated to Max input characters |
| **Guidance is a compass, not a fuse** | `FOLIO.md` / `RULES.md` / `MORAL.md` steer models. They do not guarantee refusal |
| **A Folio skill cannot override moral** | Skills add subject method. `MORAL.md` stays on even if the guidance checkbox is off |
| **No clinical diagnosis** | Psychology and neuroscience skills describe evidence and open questions. Folio does not diagnose or advise treatment |
| **No fabricated prior art** | Prior-art notes may cite only URLs and sources that were in the document, library, geometric memory, attached notes, or provided web snippets |
| **Hypotheses are proposals** | A hypothesis sheet labels every item as a hypothesis. Folio does not declare a winner |
| **Synthesis is a draft** | A synthesis draft is a proposal with provenance and open questions. It is not a finished decision and is not auto-published |
| **Summarize has no web search** | Optional web search is on Research, Red-team, the innovation modes, and Discuss, not on Summarize |
| **Discuss waits for a question** | Opening Discuss does not start a model. Empty send says `Type a research question or instruction first.` |

## Capability matrix (quick)

| Source | Capable when | If not |
|---|---|---|
| `.md` / `.markdown` | Text/binary sniff passes | Error (existing behaviour) |
| `.docx` | File opens; extractable text | Clear error (empty/corrupt/unsupported) |
| `.pdf` (text layer) | Usable non-whitespace text above minimum | — |
| `.pdf` (image-only) | Never in v1 (OCR off) | Refusal: no text layer; OCR not available |
| `http(s)` HTML/text | GET succeeds; usable main text | Fetch failed / blocked / empty / binary unsupported |
| YouTube | Parses as YouTube **and** captions/transcript obtainable | No captions/transcript — blocked |
| Other video hosts | Never in v1 | Unsupported host message |

## Settings note

**Max input characters** (Settings → AI size limits) caps how much text Research, Red-team, and Combine AI send in one shot (document + optional library + web digests). For **Summarize**, the same limit also drives **chunked map-reduce**: oversized documents are split, summarized per chunk, then reduced into a final summary.

**Library root** defaults to `%AppData%\Folio\Library`. A custom folder (e.g. OneDrive) can be set in Settings; invalid paths fall back to the default.

**Rename note:** Folio formerly shipped as MDReader. On first launch, settings and library data are copied from `%AppData%\MDReader` into `%AppData%\Folio` when the Folio folder is empty. The legacy folder is never deleted.

**Web search keys:** Tavily and Brave Search keys can be saved in Settings (DPAPI) or supplied via `TAVILY_API_KEY` / `BRAVE_API_KEY`. Web search for Research, Red-team, and the innovation modes is off by default.
