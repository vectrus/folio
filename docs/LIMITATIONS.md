# Folio multi-source ingest — limitations

This document records what multi-source ingest supports in v1 and what is explicitly excluded. Related: [SMOKE-MULTI-SOURCE.md](SMOKE-MULTI-SOURCE.md), [ORCHESTRATOR-MULTI-SOURCE.md](ORCHESTRATOR-MULTI-SOURCE.md), [ORCHESTRATOR-RESEARCH-INNOVATION.md](ORCHESTRATOR-RESEARCH-INNOVATION.md), [SCIENCE-CHECK-CONTRACT.md](SCIENCE-CHECK-CONTRACT.md).

## Supported (v1)

| Source / action | Behaviour |
|---|---|
| Markdown (`.md` / `.markdown`) | Open, edit, preview as before |
| Word (`.docx`) | Import/open → editable Markdown/plain text tab (Pandoc when available, otherwise Open XML extract) |
| PDF with text layer | Import/open → text as a workspace tab. Words, paragraphs, headings, lists, and contents entries are rebuilt from letter positions, so PDFs without space characters (LaTeX, InDesign) read normally. Page numbers and repeated running heads are left out. Tables become plain lines; pictures are not imported; a heading in body size stays a normal line. Fonts wrapped in an OpenType file are read as well; if a font still cannot be read, a note at the top says that words may be missing |
| Help | **Help** menu or **F1**: offline pages, plus a setup check for OCR tools, Ollama, Pandoc, MiKTeX, and WebView2. The check only reads. An install command runs only after you confirm it, in a visible PowerShell window |
| Public HTML URL | Fetch main text → tab / Research / Summarize input |
| YouTube **with** accessible captions/transcript | Transcript → tab / Research / Summarize |
| Combine (local) | Ordered merge of `.md` + `.docx` + text-layer `.pdf` into one Markdown tab |
| Research / Red-team / innovation modes | Run on imported tabs (same as MD) when the source passed the capability gate. Modes: Research, Red-team, Gap map, Prior art, Contradiction hunt, Cross-project transfer, Hypothesis sheet, Synthesis draft. Pick Primary and Partner slots (A/B by default; C when enabled). A Folio skill is chosen or generated first; you can edit it before Start. Optional **local library** attach and web search (on by default; Tavily / Brave with keyless fallback). Research can add files, URLs, pasted text or Markdown, memory hits, and searched links as session sources. **Save to library** stores the original document, used sources, notes, and further-reading links together. **Continue previous research** reopens that dossier, including library projects whose research was stored as source files. It restores the opened document, original source, mentioned books and articles, earlier files, and links. The library list keeps those original documents. Saving after continue updates the existing notes in that same project. Before Start, the research area accepts pasted Markdown as a session source. After a round, Model A and Model B results sit in the right-hand panes; you can edit them and add a selected passage to the chat. `MORAL.md` stays on. Hypotheses are proposals. Synthesis is a draft |
| Library (projects) | Filesystem library of Markdown copies grouped into projects; default `%AppData%\Folio\Library` or a custom root in Settings. Each project can **link a working folder** (e.g. under Documents). `agent.json` + `provenance.jsonl` sync there for token-efficient agent handoff. Save / Save As can register new files into a project. The same file, URL, paste, or Markdown body is stored once; another project gets an internal link instead of a second copy |
| Geometric memory | Local term matching across all projects, not understanding. Dutch and English texts connect only through shared words. Nearby notes can be attached to Research, Red-team, the innovation modes, Discuss, and Blog post. Research receives the matching passage, with heading, shared terms, and origin. A session gets no memory text when nothing matches well enough; a long text almost always matches something, so weak hits remain possible there. Dates show when an item was added or changed in Folio, not when its text was written, and age alone does not change the order. Changes that Folio saved before this was kept have no date. Mark an item as replaced to put the newer one first. The label "source changed" compares the source with its text when the summary, discussion, or article was saved. Any change counts, also a typo, and saving the item again does not clear it. The 3D map is a projection; the lines carry the similarity. Hide is not deleting. Trash keeps files until emptied. Analyze memory runs locally and does not hide, merge, or delete unless you choose that. Dream now suggests near-duplicates, items marked as replaced, empty items, and web-shop text to hide; it changes nothing until you accept a line, and it judges words, not meaning. Adding the same information again reuses the stored copy. Internal links do not create a second memory node. Neighbours are nearby, not proven. This is not a neural embedding API |
| Global guidance | Shared `guidance/FOLIO.md`, `RULES.md`, and `MORAL.md`. Compass for Research, Red-team, the innovation modes, Discuss, and Blog post. `MORAL.md` also stays on for Summarize. They steer; they do not guarantee. `MORAL.md` is sent in full or the session does not start |
| Folio skills | Markdown methods under `guidance/skills/`, including seeds for philosophy, psychology, neuroscience, marketing research, programming/technology, physics, history, law/policy, economics, design/HCI, education, earth/climate, and mathematics. Router reuses a strong subject match; otherwise the session Primary slot writes a skill after a human start. User can edit before the round. Clinical diagnosis is out of scope |
| Summarize | Pick Summarize and Fact-check slots (A then B by default; C when enabled). The Summarize slot writes; the Fact-check slot verifies. Inputs larger than **Max input characters** use **chunked map-reduce**. Moral compass is attached. Can save notes to a library project |
| Discuss | Human-started chat about the current tab, another open tab, research notes, an ingested document, or a library item. Model A, Model B, optional Model C, or both A and B answer only after a typed question. `MORAL.md` stays on. The document stays editable. Opening Discuss does not call a model |
| Quick note | Short notes saved as library items in the **Article ideas** project. A selected passage can seed the note. Saving starts no model. A saved note can later fill a Blog post brief. Folio does not publish the note or the draft |
| Blog post | Human-started unpublished draft from the current tab, a brief, and/or a saved quick note. One model drafts in the author's voice; a second model is optional. Research notes bring their sources along. The author edits, discusses, and accepts or rejects each proposed change. Facts, style, `MORAL.md`, and "How I think" are four separate checks, run by hand. Named people are introduced. Missing personal examples become questions for the author. Folio does not publish the post |
| Style and voice | A saved profile and own texts per language shape blog drafts. **Read aloud** makes a WAV file with a Windows voice, or with your own voice, recorded under Settings → My voice, through a Chatterbox TTS Server that you install on the same computer. Folio refuses any other address for your voice, asks you to confirm that it is yours, and marks the audio as AI-made |
| Edit selection with AI | Select text, right-click (or Edit menu) to rewrite, research, or red-team just that passage with Model A, Model B, or optional Model C. Produces an editable draft that only replaces the selection after you accept; Ctrl+Z undoes it. Opening it starts nothing. URLs not in your text or the search results are flagged or removed |
| Check science | Select text, right-click (or Edit menu, Ctrl+Shift+K). Folio checks numbers, units, named constants, and known formulas from the bundled pack. No model, no web search, no tokens. The same check is available in Research results, Discuss, and a blog draft. Inserting the report needs a confirmation. Research and Blog post can add the report as a session source |
| Convert / Export | Existing Pandoc/Edge convert still works on summary notes and other MD tabs |

Before ingest or AI work, **CapabilityGate** checks the source. If it cannot be used, the UI shows a clear reason (never a silent empty tab or silent AI run).

## OCR status

**OCR is optional and external.** Folio does not bundle OCR. If you install OCRmyPDF (with Tesseract and Ghostscript, see [OCR-SETUP.md](OCR-SETUP.md)), Folio runs it when you import a PDF that has no text layer. Without it, such PDFs are refused with a clear message.

- Only PDFs with a usable **text layer** can be imported.
- Image-only or empty-text PDFs are OCR'd on import only when OCRmyPDF is installed; otherwise they are refused with a message that OCR is not available.
- OCR output is marked with a comment at the top of the imported text. Check names, numbers, and tables against the original.
- Settings (resolution, deskew, engine) are chosen per PDF by simple heuristic rules; override with `OcrEngine` in `settings.json`. The optional Marker engine is heavy, slow without a GPU, and licensed for non-commercial use.
- The optional Ollama vision engine can invent or "correct" text and takes tens of seconds per page; it needs Ghostscript and a pulled vision model, and `auto` only uses it for PDFs of up to 30 pages.
- Figures from scanned pages are kept only with the Ollama vision engine (cropped from the page and linked in the text). Boxes can be slightly off; OCRmyPDF and Marker imports are text only.
- OCR never runs in the background and never modifies the original PDF.

## Explicit exclusions (v1)

Every item below is out of scope unless a later release says otherwise.

| Exclusion | What you see / what happens |
|---|---|
| **OCR is external** | Needs OCRmyPDF installed by you; without it image-only PDFs get a clear refusal (see OCR status above) |
| **YouTube without accessible captions/transcript** | Blocked; research/summarize/import does not proceed. Message includes that captions/transcript are required |
| **Authenticated / paywalled URLs** | Not supported. Public HTML/text only; login walls and paywalled content are not fetched as a signed-in user |
| **Non-YouTube video hosts** | Unsupported in v1 (e.g. Vimeo and similar). Clear “unsupported host” message |
| **No browser automation for YouTube** | Folio does not drive a browser to “watch” or capture audio when captions are missing |
| **Combine is content merge only** | Combined output is Markdown text sections — **not** a perfect visual layout of PDF + DOCX pages |
| **No playlist / channel bulk YouTube ingest** | Single video URLs only |
| **No OCR batch jobs** | Scanned PDFs are OCR’d one at a time on import, not in a background batch |
| **pdfserver / Blaeu remote PDF** | Still deferred; not part of this app’s ingest path |
| **CapabilityGate reasons** | When a source cannot be used, the user always sees a reason (PDF no text layer, no captions, unsupported host, fetch failure, etc.) |
| **Library stores Markdown copies** | Not live links to original files; PDF/DOCX are normalized then stored as Markdown |
| **Web search is snippets only** | Tavily, Brave, the keyless fallbacks (DuckDuckGo, Wikipedia), and scholarly indexes (DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, arXiv) return titles/URLs/snippets. DuckDuckGo is scraped and can be blocked; Wikipedia has narrow coverage; article indexes return metadata, not always the full paper. **Both** includes scholarly hits; **Articles** searches those indexes only. Web search is on by default and can be unticked per session — Folio does not auto-fetch full pages from hit URLs (use Import from URL or Search links → Add as sources for that) |
| **No neural embedding retrieval** | Geometric memory uses local term matching, not understanding. Dutch and English texts connect only through shared words. The 3D map is a projection; the lines carry the similarity. Library attach remains plain-text concatenation truncated to Max input characters |
| **Folio does not post articles** | Mark as published records the place, address, and date, and moves the article to **Published articles**. Putting it on a website is up to you |
| **Local-only projects cover library text** | A project for local models only is refused at every online model, also in follow-up questions. Discuss and Blog post also recognise such a document in a tab. Research, Red-team, Summarize, and Edit selection do not, and neither does text that you paste yourself |
| **Read aloud needs a second program for your own voice** | Folio does not include a speech model and does not train one. The server copies your voice from the first 6 to 10 seconds of one example per language, so it resembles you but is not you; more recordings do not change that. The remarks about sound are rules of thumb. Dutch needs the multilingual model. Without a graphics card it is slow |
| **The speech server keeps a copy of your voice** | Deleting the recording in Folio does not delete the copy in the server's `reference_audio` folder |
| **HTML in Markdown is cleaned** | The preview keeps ordinary tags and drops scripts, styles, frames, and forms |
| **Hiding is not deleting** | Hide from memory keeps the library item. Delete moves the item to trash. Trash keeps the files until you empty the trash |
| **Guidance is a compass, not a fuse** | `FOLIO.md` / `RULES.md` / `MORAL.md` steer models. They do not guarantee refusal |
| **A Folio skill cannot override moral** | Skills add subject method. `MORAL.md` stays on even if the guidance checkbox is off |
| **No clinical diagnosis** | Psychology and neuroscience skills describe evidence and open questions. Folio does not diagnose or advise treatment |
| **No fabricated prior art** | Prior-art notes may cite only URLs and sources that were in the document, library, geometric memory, attached notes, or provided web snippets |
| **Hypotheses are proposals** | A hypothesis sheet labels every item as a hypothesis. Folio does not declare a winner |
| **Synthesis is a draft** | A synthesis draft is a proposal with provenance and open questions. It is not a finished decision and is not auto-published |
| **Summarize has no web search** | Optional web search is on Research, Red-team, the innovation modes, and Discuss, not on Summarize |
| **Discuss waits for a question** | Opening Discuss does not start a model. Empty send says `Type a research question or instruction first.` |
| **Check science covers numbers, not papers** | It checks calculations, units, named constants, and formulas in the bundled pack. It does not read papers and does not judge qualitative claims; those stay `not checked locally` |
| **A numerical check is not a proof** | `agrees` means the numbers fit. It does not prove a theorem, and it does not show that a formula was the right one to use |
| **Check science can miss part of a sentence** | A sentence counts as checked when one part of it was checked. Another number in that sentence may have been skipped without a line in the report |
| **Check science is local** | It spends no model tokens and works offline. The pack is small and has a version, which the report names. Folio ships only this bundled pack; a larger optional pack does not exist yet |
| **A very long report can be cut** | A local check goes first among the session sources, and web results shrink before it does. A report longer than the space for session sources (a third of Max input characters) is still cut, with `(truncated)` at the end |
| **Article checks come from a model** | "No remarks" means that the model found nothing, not that the article is right. Without a second model, the writer checks its own work. Folio verifies that a quoted passage and its basis exist, not that the remark is correct. The facts check knows only the attached sources; long sources are shortened and may miss the passage that matters. "How I think" uses texts that share words with the article, and leaves out private projects |
| **Older research notes may have no source list** | Notes made before Folio recorded this get their sources back only when they were saved to the library with the session. Otherwise Blog post says so and attaches only links that stand in the notes. The same happens if you remove the "Folio session" line, or open the notes with another library. A library source that was changed since then is attached as it is now |
| **Blog draft is unpublished** | Opening Blog post does not call a model. Start needs a document or a brief. Empty follow-up starts nothing. The draft is not posted to the website |

## Capability matrix (quick)

| Source | Capable when | If not |
|---|---|---|
| `.md` / `.markdown` | Text/binary sniff passes | Error (existing behaviour) |
| `.docx` | File opens; extractable text | Clear error (empty/corrupt/unsupported) |
| `.pdf` (text layer) | Usable non-whitespace text above minimum | — |
| `.pdf` (image-only) | OCRmyPDF is installed and finds text | Refusal: no text layer; OCR not available / OCR failed (with reason) |
| `http(s)` HTML/text | GET succeeds; usable main text | Fetch failed / blocked / empty / binary unsupported |
| YouTube | Parses as YouTube **and** captions/transcript obtainable | No captions/transcript — blocked |
| Other video hosts | Never in v1 | Unsupported host message |

## Settings note

**Max input characters** (Settings → Limits) caps how much text Research, Red-team, and Combine AI send in one shot (document + optional library + web digests). For **Summarize**, the same limit also drives **chunked map-reduce**: oversized documents are split, summarized per chunk, then reduced into a final summary. Local Ollama slots use a smaller limit when the chosen context cannot hold that much text.

**Library root** defaults to `%AppData%\Folio\Library`. A custom folder (e.g. OneDrive) can be set in Settings; invalid paths fall back to the default.

**Rename note:** Folio formerly shipped as MDReader. On first launch, settings and library data are copied from `%AppData%\MDReader` into `%AppData%\Folio` when the Folio folder is empty. The legacy folder is never deleted.

**Web search keys:** Tavily and Brave Search keys can be saved in Settings (DPAPI) or supplied via `TAVILY_API_KEY` / `BRAVE_API_KEY`. Web search is on by default in Research, Red-team, the innovation modes, Discuss, Blog post, and Edit selection, and can be unticked per session.

## Model providers

Slots can use Anthropic, OpenAI, Gemini, Hugging Face, local Ollama, Guidance AI (company), or another OpenAI-compatible server. See [MODEL-SETTINGS.md](MODEL-SETTINGS.md).

| Limit | What it means |
|---|---|
| **Live tests** | Automated tests use fake HTTP. Guidance AI, Gemini, and Hugging Face were not tested live in this release. Anthropic and OpenAI request snapshots cover the default complete call |
| **Temperature** | Many current models ignore or reject temperature, including `claude-sonnet-5-5` and `gpt-5`. Folio leaves the parameter out and says so. A lower temperature does not make answers more true |
| **Local models** | A local model reads less text than the cloud default and is weaker at checking. Folio refuses or splits text that does not fit; it does not answer from a silently shortened prompt |
| **Hugging Face** | Requests go to a third-party host behind Inference Providers |

### Findings F1–F12

| Finding | Status | Proving test |
|---|---|---|
| F1 Provider enum with two values | Fixed | `ConnectionMilestoneTests.ExistingSettingsFile_LoadsModelsPairsAndKeys_AndWritesSafetyCopy` |
| F2 Hard-coded OpenAI address | Fixed | `CompatibleProviderTests.List_Answer_Continuation_RateLimit_AndErrors` |
| F3 OpenAI-only model filter | Fixed | `CompatibleProviderTests.List_Answer_Continuation_RateLimit_AndErrors` |
| F4 Slot usable only with a key | Fixed | `ConnectionMilestoneTests.SlotWithoutKeyRequirement_IsReadyInEveryWindow` |
| F5 Fixed OpenAI temperature | Fixed | `RequestRulesTests.Gpt5_ReceivesNoTemperature_Gpt52_OnlyWhenEffortOff_Gpt4o_GetsAutomatic` |
| F6 Models that refuse temperature | Fixed | `RequestRulesTests.ClaudeSonnet55_NeverReceivesTemperature` |
| F7 Ollama silent truncate | Fixed | `OllamaMilestoneTests.LongDocument_RefusesRatherThanAnsweringFromPartialText` |
| F8 Limits from the model name | Fixed | `ConnectionMilestoneTests.LocalModelNamedGpt4oMini_DoesNotGetOpenAiLimits` |
| F9 Unreadable settings overwritten | Fixed | `AppSettingsProtectionTests.DamagedFile_LeavesSavedKeysRecoverable` |
| F10 Settings draft drops fields | Fixed | `AppSettingsProtectionTests.OpeningAndSavingSettingsWithoutChanges_KeepsEveryFieldIncludingOcr` |
| F11 Factory keyed only by provider | Fixed | `ConnectionMilestoneTests.TwoCustomConnections_SameModelId_ReachOwnServerWithOwnKey` |
| F12 Empty thinking continues | Fixed | `CompatibleProviderTests.EmptyOutputAtLimit_StopsAfterOneCall` |
