# Smoke checklist — multi-source ingest and research modes

Manual smoke for Folio after multi-source work. Related: [LIMITATIONS.md](LIMITATIONS.md).

**Prereqs:** Build/run `src/Folio.App`. Have sample `.md`, text `.docx`, text-layer `.pdf`, and an image-only/empty-text `.pdf`. API keys in Settings for Summarize/Research. Network for URL/YouTube cases.

Mark each row Pass / Fail. Stop on unexpected crash.

## M1 — Local DOCX / PDF ingest

| # | Step | Expected | Pass? |
|---|---|---|---|
| 1 | Open/import a `.docx` with text | Tab opens with visible extracted content | |
| 2 | Open/import a text-layer `.pdf` | Tab opens with visible extracted text | |
| 3 | Open/import an **image-only** (or empty-text) PDF | Friendly refusal that OCR is not available; no crash, no empty research tab (**negative**) | |
| 4 | Open an existing `.md`, edit, toggle preview | Edit/preview still works as before | |

## M2 — Mixed combine

| # | Step | Expected | Pass? |
|---|---|---|---|
| 5 | Combine `.md` + `.docx` + text-layer `.pdf` (ordered) | One untitled Markdown tab containing all sections | |
| 6 | Combine including an **image-only** PDF plus good files | Image-only file **skipped** with reason; others still combine | |

## M3 — URL + YouTube

| # | Step | Expected | Pass? |
|---|---|---|---|
| 7 | Import a public HTML article URL | Tab / Research input populated with main text | |
| 8 | YouTube URL **with** captions | Transcript available in tab / Research | |
| 9 | YouTube URL **without** captions/transcript | Blocked message (captions required); no silent empty AI run (**negative**) | |
| 10 | Non-YouTube video host URL (e.g. Vimeo-style) | Unsupported video host message | |

## M4 — Summarize + convert

| # | Step | Expected | Pass? |
|---|---|---|---|
| 11 | Summarize current tab (MD or imported doc) | Notes tab with summary (and verification if the Fact-check slot runs). Summarize and Fact-check default to A then B | |
| 12 | Summarize oversized input (lower **Max input chars** in Settings, or use a long doc) | Progress/status shows **chunked map-reduce**; final summary still produced | |
| 13 | Convert the summary notes tab (e.g. to DOCX/PDF) | Existing Convert still works | |

## Library + optional web search

| # | Step | Expected | Pass? |
|---|---|---|---|
| 14 | Library → Library… → New project → Add file / Add current tab to project | Project lists items; open item opens a tab | |
| 15 | Research with **Library…** attach (project or subset) | Status shows library included; notes mention library context | |
| 16 | Research/Red-team with **Include web search** (Tavily and/or Brave keys in Settings) | Status shows search ran; notes can cite result URLs. Default **Both** can also include DOAJ and other article indexes | |
| 16b | Research → Search links…, choose **Articles**, search a scholarly topic | Hits come from DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, or arXiv; links can be opened or kept as further reading | |
| 17 | Settings → custom library root, then open Library | Uses the chosen folder; Reset restores AppData default | |
| 18 | Library → Guidance, rules, and moral… | FOLIO.md / RULES.md / MORAL.md / Folio skills open; Save keeps edits | |
| 19 | Add related items in two projects, then Library → Geometric memory… | Both items appear as nodes; neighbours can cross projects. Rebuild and Open item labels are fully visible | |
| 19b | Add the same file or URL twice to memory or a library project | Folio reuses the stored copy. Memory shows one node. A second project gets an internal link, not a second body | |
| 20 | Research / Red-team with default Guidance + Memory checks | Status mentions guidance and memory; notes record that they were included |
| 20b | Research → Add file… with a book or PDF, then Start | Session sources lists the file; notes can use its contents instead of saying the book is missing |
| 20b2 | Research → Add text… and paste Markdown from another agent | Session sources lists the pasted text; a later round can use it |
| 20c | Research → Search memory… / Search links… | Memory hits can be added; searched links appear as further reading and can be opened. Provider list includes Articles |
| 20d | After a research round, Save to library, then Research → Continue previous research… | Original document, used files, notes, and links reopen together. Ask a follow-up or expand with a new round. Save updates the existing notes in that same project |
| 20d2 | Research two different tabs that are both called "Untitled" and save both to the same project | The project holds both documents with their own text. Saving either session again updates its own document and adds no copies |
| 20e | Open a library research document, then Research document | The original source, mentioned books, earlier files, and links are attached. The library list shows the original documents, not generated human/AI copies. Paste Markdown in the empty research area before Start |
| 21 | Research a philosophy text, then a warehouse/logistics text | Philosophy reuses the seed skill. Unknown subject asks the Primary slot to generate a skill; review it, then Start again. Moral stays visible | |
| 22 | Research a marketing text, a programming text, and a physics text | Each reuses its seed skill (`marketing-research`, `programming-technology`, `physics`) | |
| 23 | Research a history text, a law/policy text, and a mathematics text | Each reuses its new seed skill (`history`, `law-policy`, `mathematics`). A warehouse/logistics text still needs skill generation | |

## Innovation research path

| # | Step | Expected | Pass? |
|---|---|---|---|
| 24 | Research → Gap map… without pressing Start | Window opens; no model call. Constraint brief is visible. Skill line is shown | |
| 25 | Gap map → Start, then empty Ask both | A then B run. Empty follow-up says `Type a research question or instruction first.` Notes mention Gap map, skill, and moral | |
| 26 | Research → Prior art… with web search off | Notes cite only sources present in the document or attached library. Unknown stays unknown | |
| 27 | Research → Contradiction hunt… | Both sides of each conflict stay visible | |
| 28 | Research → Cross-project transfer… with memory on, then with an empty library | Neighbours are named when present and marked nearby, not proven. Empty memory still runs on the document | |
| 29 | Research → Hypothesis sheet… | Every item is labelled as a hypothesis and has a next check. Notes stay locked until B finishes | |
| 30 | Research → Synthesis draft… with a document or brief; Save only if you choose | Draft has provenance and open questions. B verification runs. Library is unchanged until Save | |
| 31 | Research → Research document… and Red-team… and Summarize… | Existing Research, Red-team, and Summarize still work. Moral stays on. Primary/Partner default to A/B | |
| 31b | Settings → Add a third model, then Research with C+A and Red-team with B+C | Each window can switch slots. Opening a window still starts nothing | |
| 32 | Check the main sidebar and top menus | File stays short. Research, Library, and Tools hold grouped commands. The start screen and sidebar labels are visible | |
| 32b | Start Research, Blog, Red-team, Discuss, or Summarize, then press Stop or Close during a round | The round stops. The window stays open until you confirm. Esc does the same as Close | |
| 33 | Open research notes, then Discuss. Do not type a question | Discuss opens. No model call. The notes tab stays editable | |
| 34 | Select a passage in the notes, Quote selection, Ask A or Ask B (Ask C if Model C is enabled) | The agent answers that part. Empty Send says `Type a research question or instruction first.` | |
| 35 | Library → Discuss on a stored item, or Discuss an imported tab | The chosen document is the source. Open as tab keeps it editable | |
| 36 | File → Quick note…, type a thought, Save. Reopen Quick note and Use as article idea | Note is stored in library project Article ideas. Blog post opens with that note as the brief. No model call until Start | |
| 36b | Research → Blog post… without pressing Start | Window opens. Voice profile is visible. Saved note… can fill the brief. Add file…, Add URL…, Search memory…, and Search links… are visible. No model call | |
| 37 | Blog post with an empty tab and an empty brief, then Start | Folio says `Open a document or type a blog brief first.` No model call | |
| 38 | Blog post Start with a brief, leave author examples empty, then empty Ask both | A writes, B checks. Draft asks the author for examples. Empty follow-up says `Type a research question or instruction first.` Notes stay unpublished | |

## M9 — Geometric memory

Use a **copy** of the library. Do not hide, delete, or rebuild the live library until a backup exists.

| # | Step | Expected | Pass? |
|---|---|---|---|
| 39 | Open Geometric memory on a library copied from an older `memory.json` | The index migrates or rebuilds. A backup folder appears under the copy. The live library is unchanged | |
| 40 | Drag the map to rotate, scroll to zoom, switch 2D / 3D | The map moves. Folio stays offline; no CDN script loads | |
| 41 | Select a connection | Shared terms or the edge kind are visible. Proximity is not treated as proof | |
| 42 | Hide an item, then restore it | Hide keeps the library item. Restore returns it to memory and the map | |
| 43 | Delete an item, then restore it from Trash | Delete asks first. Trash keeps the files until emptied. Restore returns the same text | |
| 44 | Analyze memory… | Themes, bridges, orphans, near-duplicates, and gaps appear. No model call. A gap is phrased as a question | |
| 45 | Research → Memory map…, analyze, Add to session | Selected nodes arrive as session sources. Start is still required | |
| 46 | Disconnect the network and repeat map, search, and analyze | Map, search, hide, and analyze still work offline | |
| 46a | Dream now, with a duplicate, an empty note, and two notes that differ in one number | The first two are suggested. The two notes are only mentioned. Nothing is hidden yet | |
| 46b | Hide one suggestion, press Undo, then choose Never suggest again and dream again | Undo brings it back. The refused suggestion stays away | |
| 46c | Right-click an older note, choose Replaced by a newer item…, and pick the newer one | The details show both the date and the mark. A session on the subject gets the newer note first. No longer replaced removes the mark | |
| 46d | Dream now with a marked note | It is listed under Marked as replaced, with the newer one named | |
| 46e | Save a summary of a library item, then change the item | The Library window shows "source changed" at the summary. After deleting the item it shows "source removed". The summary itself stays the same | |

## M10 — Model providers (copy of settings)

Work on a **copy** of `%AppData%\Folio`. Do not upgrade the live settings until this copy has been checked.

| # | Step | Expected | Pass? |
|---|---|---|---|
| 47 | Copy the real settings folder, point a test run at the copy, open Folio | `settings.pre-providers.json` exists. Keys still work. Model A/B ids are unchanged | |
| 48 | Settings → Connections: Test each configured connection | Status names the connection. A saved key is not shown | |
| 49 | Put a local Ollama model in a slot and run Discuss once | Answer arrives, or a clear refusal if the text does not fit. Notes show what was sent | |
| 50 | Answers → set Write to Creative on `claude-sonnet-5-5` | Preview says temperature is not supported | |
| 51 | Stop Ollama, open Research | Window opens without delay. Message says to start Ollama | |
| 52 | Add a custom connection, assign it to a slot, Remove it | Folio names the slot and asks for another connection. The slot is never left empty | |
| 53 | Open the upgraded copy with the previous Folio version | Anthropic and OpenAI keys still load | |

## M11 — Check science

Works without any model configured. Turn the network off for these rows if you can.

| # | Step | Expected | Pass? |
|---|---|---|---|
| 54 | Type `The box needs 3 kg * 4 m/s^2 = 15 N of force.`, select it, press Ctrl+Shift+K | `disagrees`, local result `12 N`. The document is unchanged | |
| 55 | Check `The speed of light is 3×10^8 m/s.` | `rounded agreement`, with 299792458 m/s as the local result | |
| 56 | Check `Newton was born in 1643.` | `not checked locally`. Research the unchecked claims… is enabled | |
| 57 | Press Insert report after selection, answer No, then again with Yes, then Ctrl+Z in the editor | No changes nothing. Yes adds the report below the paragraph. Ctrl+Z removes it | |
| 58 | Open as notes tab | A new tab holds the report. The source tab is unchanged | |
| 59 | Research → Add → Check science in this document… → Add as session source. Do not press Start | The source list shows `local check`. No model call | |
| 60 | The same in Blog post | The source list shows `local check`. No model call | |
| 61 | After a research round, select a sentence in the Model A result and press Check science | A local report opens. No new answer is requested | |
| 62 | Discuss: quote a calculation and press Check science | A local report opens. Nothing is sent | |
| 63 | Row 56, then Research the unchecked claims… | Research selection opens with the claim filled in. Nothing runs until Research is pressed | |

## Sign-off

| | |
|---|---|
| Date | |
| Build / branch | |
| Tester | |
| Notes | |
