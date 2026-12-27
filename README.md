# Folio

**Folio** is a Windows Markdown workspace for serious research.

Open sources, edit with a live preview, import documents and URLs, then run dual-model **research**, **red-team**, **gap map**, **prior art**, **contradiction hunt**, **cross-project transfer**, **hypothesis sheet**, **synthesis draft**, and **summarize** sessions. Settings keep Model A and Model B, and you can add optional Model C so Research can use one pair and Red-team another. After notes are open, **Discuss** lets you keep editing the document and ask Model A, Model B, optional Model C, or both A and B about the whole text or a quoted passage. Select any passage and **right-click** to have Model A, Model B, or Model C rewrite it as a draft you accept, or to research or red-team just that passage. **Check science** (Ctrl+Shift+K) tests numbers, units, named constants, and known formulas on your computer, with no model and no web search. **Quick note** stores an article idea without starting a model. **Blog post** drafts an unpublished piece in the author's voice. Web search is on by default and falls back across several sources. PDF import rebuilds words and paragraphs from letter positions, so PDFs without space characters read normally. Scanned PDFs can be OCR'd when OCRmyPDF is installed. **Help** (F1) has offline pages and a setup check for optional programs. Folio stays with facts and open discussion. A person starts each round; the chosen models wait for that start. Keep work organized in **library projects** with linked folders and a compact `agent.json` handoff so the next person—or agent—can continue without re-reading everything.

---

## What it does

| Capability | Description |
|---|---|
| **Edit & preview** | Side-by-side Markdown editor and WebView2 preview |
| **Import** | Local `.md`, `.docx`, `.pdf` (scanned PDFs through optional OCR, see [docs/OCR-SETUP.md](docs/OCR-SETUP.md)); public HTML URLs; YouTube when captions/transcripts are available. Text-layer PDFs rebuild words, paragraphs, headings, lists, and contents entries from letter positions, so PDFs without space characters (LaTeX, InDesign) read normally. Page numbers and repeated running heads are left out |
| **Combine** | Merge multiple documents into one Markdown tab. Optional AI coherence can use Model A, B, or C |
| **Research** | After **Start research round**, the Primary slot investigates the subject; the Partner slot verifies and extends. Defaults are A then B. The Research window keeps the chat on the left and Model A / Model B results on the right. You can edit those results, select a passage, and add it to the chat. Notes keep facts, method limits, competing interpretations, and open questions, including your edits. Add library documents, files, URLs, pasted text or Markdown, memory hits, and links in the Research window so the agents can read them. **Save to library** keeps the original document, used sources, notes, and further-reading links in one project. **Continue previous research** reopens that dossier so you can continue or expand, including library research saved as ordinary source files. It brings back the opened document, the original source, mentioned books and articles, earlier files, and links. The library list keeps those original documents. Saving after continue updates the existing notes in that same project. Before Start, paste Markdown in the research area; that paste becomes a session source |
| **Red-team** | Dual-model critique of a document or research dossier, using the active Folio skill’s red-team angle. Pick Primary and Partner slots before Start |
| **Gap map** | Optional constraint brief, then Primary maps known facts, weak claims, missing evidence, unasked questions, and candidate gaps; Partner checks overclaim. Uses the same Primary/Partner slots as Research |
| **Prior art** | Primary lists earlier approaches only from sources that were actually provided; unknown stays unknown |
| **Contradiction hunt** | Primary lists claims that cannot all be true; Partner checks whether each conflict is real or a wording difference |
| **Cross-project transfer** | Primary proposes ideas from geometric-memory neighbours (nearby, not proven); Partner attacks weak transfers |
| **Hypothesis sheet** | Primary writes 3–5 labelled hypotheses with a next check; Partner attacks the weakest. You keep, kill, or rewrite |
| **Synthesis draft** | After research work, Primary writes one Markdown proposal with provenance; Partner fact-checks. The draft is not a decision |
| **Summarize** | Pick the Summarize and Fact-check slots (A then B by default). Map-reduce summarization for long inputs; the Fact-check slot verifies the summary. `MORAL.md` is attached |
| **Discuss** | Chat with Model A, Model B, optional Model C, or both A and B about the current tab, another open tab, research notes, an ingested document, or a library item. Quote a passage, keep editing, insert a reply, and save discussion notes. Opening Discuss starts nothing |
| **Quick note** | Jot a short thought without opening a document. Folio stores it in the **Article ideas** library project. Later, **Use as article idea** or **Blog post → Saved note…** fills the unpublished blog brief. Saving a note starts no model |
| **Blog post** | Human-started unpublished draft in the author's voice: readable for a philosopher, a physicist, and a reader with no prior knowledge. Named people are introduced. Sources stay linked. Add library documents, files, URLs, pasted text or Markdown, memory hits, and search links; the draft can offer further reading with those links. If a personal example is missing, the draft asks the author. The Writer slot drafts; the Checker slot reviews tone, claims, and provenance. Nothing is published |
| **Library projects** | Catalog of Markdown copies, optional linked workspace under Documents, provenance + `agent.json`. The same file or text is stored once; other projects link to that copy |
| **Geometric memory** | Local term matching across projects, not understanding. The Memory window shows a rotatable 3D map; the lines carry the similarity, and the positions are an overview. Research receives the matching passage. Hide keeps the library item; Delete moves it to trash until you empty the trash. **Analyze memory…** reports themes, bridges, orphans, near-duplicates, and gaps without a model call. **Dream now** tests its own clean-up ideas and leaves a morning report; nothing is hidden until you accept it, and you can undo it. Every passage a session receives shows its dates, and you can mark an item as replaced by a newer one. Summaries, discussions, and articles get a label when a source changed or was removed after they were saved. Search memory and add notes, books, and links. Re-adding the same information reuses the stored copy |
| **Edit selection with AI** | Select text, then right-click (or Edit menu, Ctrl+Shift+E) to rewrite it with Model A, Model B, or optional Model C from your instructions and context. You get an editable draft beside the original and must accept it; Ctrl+Z undoes it. The same dialog can **Research** (Ctrl+Shift+R) or **Red-team** (Ctrl+Shift+T) the selection or your draft, with web search, and feed those notes into the next rewrite. Opening it starts nothing |
| **Check science** | Select a sentence, then right-click (or Edit menu, Ctrl+Shift+K). Folio checks numbers, units, named constants, and known formulas on your computer. No model, no web search, no tokens. You see what agrees, what disagrees, and what was not checked. Copy the report, open it as a notes tab, or insert it below the paragraph after a confirmation; Ctrl+Z undoes that. The same button sits in the Research results, in Discuss, and in a blog draft. In Research and Blog post, **Add → Check science…** shows the report first, and **Add as session source** lets the models read it instead of redoing the arithmetic. **Research the unchecked claims…** opens Research selection with the remaining claims filled in; it waits for your click |
| **Web search** | On by default in Research, Red-team, the innovation modes, Discuss, Blog post, and Edit selection. Tavily and Brave when keyed; if a provider fails, returns nothing, or has no key, Folio falls back to the other key, then keyless DuckDuckGo and Wikipedia. **Both** also searches scholarly articles in DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, and arXiv. Choose **Articles** to search those indexes only. Models may cite only URLs that were provided |
| **OCR (optional)** | Image-only PDFs are OCR'd on import when OCRmyPDF and Tesseract are installed (best quality with `tessdata_best`). Folio profiles each PDF and chooses settings (optionally a local Ollama vision model or the Marker/Surya engine for hard layouts). With the Ollama engine, figures and photos are cropped from the scan and linked in the text (saved next to the `.md` on Save As). Output is marked as OCR; the original is never changed |
| **Articles** | Research, a discussion, or any other document can be the input for an article: **Write article…** in Research, Discuss, and the Library, or **Choose documents…** in Blog post. Drafts live in **Article drafts**. **Mark as published** records where and when, and moves the article to **Published articles**. Folio does not post it |
| **Style and voice** | Edit and save a voice profile per language, add your own texts as examples, and let a model suggest a profile from them. Record your voice once, and **Read aloud** speaks a text or selection with it through a [Chatterbox TTS Server](https://github.com/devnen/Chatterbox-TTS-Server) on the same computer, or with a Windows voice without one. The recording is never sent to another computer, and the audio is marked as AI-made |
| **Privacy per project** | A library project can be open to every session, only to sessions that attach it, or only to models on this computer. Each session names the services its text goes to |
| **Recovery** | Unsaved tabs and AI rounds survive a crash. Deleted projects and replaced versions go to the trash |
| **Global guidance** | Shared `FOLIO.md`, `RULES.md`, and `MORAL.md` (a compass, not a lock). `MORAL.md` is always sent in full. Moral stays on for Research, Red-team, innovation modes, Summarize, Discuss, and Blog post |
| **Folio skills** | Subject method chosen or generated before a research round. Facts, open discussion, and a red-team angle. Skills cannot override `MORAL.md` |
| **Convert / export** | Pandoc / Edge-based export when available |
| **Help and setup check** | **Help** menu or **F1**. Offline pages on importing, OCR, local Ollama, models, and shortcuts. **Setup check** shows which optional programs are installed, with an install command and download page for the rest. The installer shows the same overview in short |

Explicit product limits (OCR only via an installed OCRmyPDF, see [docs/OCR-SETUP.md](docs/OCR-SETUP.md); YouTube without captions blocked, etc.) are documented in [`docs/LIMITATIONS.md`](docs/LIMITATIONS.md).

---

## Requirements

- **Windows** 10/11 (x64)
- **[.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)** (for framework-dependent builds)
- Optional: [Pandoc](https://pandoc.org/) for richer DOCX/export paths
- Optional: Anthropic, OpenAI, Gemini, Hugging Face, Guidance AI (company), another OpenAI-compatible server, or local Ollama for AI features (Model A, Model B, and optional Model C). See [docs/MODEL-SETTINGS.md](docs/MODEL-SETTINGS.md)
- Optional: Tavily and/or Brave Search keys (web search also works without keys through DuckDuckGo, Wikipedia, and scholarly article indexes such as DOAJ)
- Optional: [OCRmyPDF](https://ocrmypdf.readthedocs.io/), Tesseract, and Ghostscript for scanned PDFs — see **Help → Setup check** in Folio or [docs/OCR-SETUP.md](docs/OCR-SETUP.md)

---

## Install

### Option A — Build from source

```bash
git clone https://github.com/vectrus/folio.git
cd folio
dotnet build Folio.sln -c Release
dotnet run --project src/Folio.App -c Release
```

### Option B — Publish a local executable

```bash
dotnet publish src/Folio.App/Folio.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/release-win-x64
```

Run `artifacts/release-win-x64/Folio.exe` (requires the .NET 9 Desktop Runtime).

### Option C — Self-contained installer (optional)

If you use the Inno Setup script:

```bash
dotnet publish src/Folio.App/Folio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64
ISCC installer/Folio.iss
```

The setup file is written to `dist/Folio-Setup-1.3.1.exe`.

---

## Quick start

1. Launch **Folio** → **New Markdown file** or **Open**.
2. Open **Edit → Settings…**. On **Connections**, add keys or a local Ollama address. On **Models**, pick the connection and model for A / B, and tick **Add a third model (Model C)** if you want to switch models, for example Research with one pair and Red-team with another. **Answers** sets temperature per activity and shows what will be sent.
3. Use **File → Quick note…** (or **Ctrl+Shift+N**) to jot an article idea. Later open **Research → Blog post…** and choose **Saved note…**, or press **Use as article idea** on the note. Use **Research → Research document…**, **Continue previous research…**, **Red-team…**, **Gap map…**, **Prior art…**, **Contradiction hunt…**, **Cross-project transfer…**, **Hypothesis sheet…**, **Synthesis draft…**, **Summarize…**, **Discuss document…**, or **Blog post…** on the current tab. The sidebar offers the same common actions. A round can be stopped with **Stop** without closing the window. Blog post can also start from a brief when the tab is empty. In Research or Blog, add library documents, files, URLs, pasted text or Markdown, memory hits, or searched links before or during the session.
   To change just one passage: select it, **right-click → Edit selection with AI…**, choose Model A, B, or C, say what should change, and press **Rewrite**. Review the draft, optionally **Research** or **Red-team** it, rewrite again, then **Accept and replace selection**. Nothing changes until you accept.
   To check a calculation, a unit, a named constant, or a known formula: select it, **right-click → Check science…** (or **Ctrl+Shift+K**). Folio writes a local report. Copy it, open it as a notes tab, or insert it below the paragraph after you confirm. In Research and Blog post, **Add → Check science…** shows the report first; **Add as session source** lets the models read it. Press **F1** in any window for the matching help page.
4. In Research, Red-team, or an innovation mode, pick the **Primary** and **Partner** model slots, check the **Folio skill** line, then press **Start**. Summarize uses **Summarize** and **Fact-check** slots; Blog post uses **Writer** and **Checker**. Research can use one pair and Red-team another. Open **Folio skill…** to view or edit the method. If no stored skill fits, the session Primary slot first writes one for you to review; press Start again for the round. Follow-up buttons need a typed question.
5. Open **Library → Library…** to create a project, **Link folder…** to a Documents path, and save notes back into the project.
6. Open **Library → Guidance, rules, and moral…** to edit the shared compass and Folio skills. **Library → Geometric memory…** shows the cross-project 3D map. Drag to rotate, scroll to zoom, and open **Analyze memory…** for a local report. Research and Blog can open the same map and add selected nodes to the session.
7. **Save** / **Save As** can register the file into a library project and write into its linked workspace.

### Check science

**Check science** runs on the selected text. Opening the window starts nothing else. The bundled pack holds physical constants, SI units, common formulas, and mathematical identities, each with a source. Statuses are `agrees`, `rounded agreement`, `disagrees`, `unit mismatch`, `unknown constant or formula`, and `not checked locally`. A numerical check is not a proof. Claims that are not numbers stay `not checked locally`. **Research the unchecked claims…** opens Research selection with those claims filled in, and waits for your click. Details: [`docs/SCIENCE-CHECK-CONTRACT.md`](docs/SCIENCE-CHECK-CONTRACT.md).

### Research, red-team, innovation modes, and Folio skills

Research, Red-team, and the innovation modes wait for **Start**. Pick **Primary** and **Partner** first if you want slots other than A and B. After the opening round, **Ask A**, **Ask B**, and **Ask both** still name the two session roles, even when those roles are filled by other slots. Those buttons need a typed question. Empty follow-up starts nothing. In Research and the innovation modes, Model A and Model B results stay on the right; edit them if needed, select a passage, and use **Add selection to chat**. `MORAL.md` stays on. A Folio skill cannot override the moral compass.

**Discuss** opens a chat beside the editor. It does not call a model until you type a question and press **Send**, **Ask A**, **Ask B**, **Ask C** (when Model C is enabled), or **Ask both**. The source can be the current tab, another open tab, or a library item. **Quote selection** asks about one passage. You can keep editing the document, insert the last reply into the current tab, and save the discussion as notes. Empty send starts nothing.

**Blog post** waits for **Start blog draft**. Opening the window starts nothing. Pick Writer and Checker slots if you do not want the A/B defaults. The voice profile follows the book and the published notes: first person, everyday analogies, named people introduced, sources linked, humble claims, humour that may ridicule the author. If you did not supply a personal example, the draft asks you instead of inventing one. The result is an unpublished draft. Empty follow-up starts nothing. `MORAL.md` stays on.

Folio reads the document title and a short head, then matches a stored skill by subject. A strong match is reused. An unknown or mixed subject gets a generated skill from the session Primary slot. You review that skill, then start the round again. Seed skills shipped with Folio:

- `general-facts` — fallback method for any subject
- `philosophy`
- `psychology`
- `neuroscience`
- `marketing-research`
- `programming-technology`
- `physics`
- `history`
- `law-policy`
- `economics`
- `design-hci`
- `education`
- `earth-climate`
- `mathematics`

Each skill is Markdown with **When to use**, **Evidence standard**, **Method**, **Open discussion**, **Prompt**, and **Red-team angle**. Generated skills are saved so a later, nearby subject can reuse them. Psychology and neuroscience skills describe evidence and open questions. Folio does not diagnose or advise treatment. Marketing research keeps measured findings apart from promotion, and it does not propose dark patterns.

`MORAL.md` stays on in skill generation, research, red-team, innovation modes, and summarize. The guidance checkbox only turns `FOLIO.md` and `RULES.md` on or off. A skill cannot override the moral compass.

### Sources and memory

In Research and Blog post, a model can get your material in two ways:

| | What the model gets | When to use it |
|---|---|---|
| **Source** | The text of the documents you add yourself | The model has to read this document |
| **Memory** | Short passages from your library that match the subject | You want related work to come along by itself |

- **Library documents are in memory already**, unless you hide them from memory or limit who may read their project. You do not have to save them again.
- **Add → Add from library…** puts documents in the **Sources** list, where you can also remove them. Filter by project, or use **Select all**. Nothing is copied. You can still add sources after the first round.
- **Keep new sources in memory** is for new files, links, and pasted text. Folio then stores them in the library as well, so later sessions find them.
- Sources may fill a third of **Max input characters** (Settings). If they do not all fit, they share that space: short ones stay whole, long ones keep their first part, and Folio says how many were shortened. Choose fewer sources or raise the limit to give the models more.

### Library & agents

Each project keeps a catalog under `%AppData%\Folio\Library` (or a custom library root in Settings). When a working folder is linked, Folio syncs:

- `agent.json` — compact index (read this first)
- `provenance.jsonl` — append-only creation history
- `folio-project.json` — link back to the library project id

Do **not** dump every Markdown file into an agent prompt. Prefer `agent.json`, then open only the focus item ids you need.

The library root also keeps a common memory and a shared compass:

- `memory/memory.json` and `memory/brief.md` — geometric memory across projects, including passage ranges used for retrieval
- `memory/dream.json` — suggestions you never want to see again, as ids only. It exists once you use that button
- `guidance/FOLIO.md` — global instruction
- `guidance/RULES.md` — standing rules
- `guidance/MORAL.md` — what the work serves and where it stops: understanding before output, traceable sources, the person as author, own voice only. An unedited older version is replaced on update; your own text stays
- `guidance/voice/` — your voice profile per language, and your own texts as examples of style
- `guidance/skills/` — Folio skills (`general-facts`, `philosophy`, `psychology`, `neuroscience`, `marketing-research`, `programming-technology`, `physics`, `history`, `law-policy`, `economics`, `design-hci`, `education`, `earth-climate`, `mathematics`, plus generated skills)

These guidance files give reasons. They are not a fuse. Human review remains the last layer.

Legacy **MDReader** AppData is copied into Folio on first launch (the old folder is not deleted).

---

## Development

```bash
dotnet test Folio.sln -c Release
```

Solution: [`Folio.sln`](Folio.sln)  
App: [`src/Folio.App`](src/Folio.App)  
Tests: [`src/Folio.Tests`](src/Folio.Tests)

Manual smoke checklist: [`docs/SMOKE-MULTI-SOURCE.md`](docs/SMOKE-MULTI-SOURCE.md).  
Product limits: [`docs/LIMITATIONS.md`](docs/LIMITATIONS.md).  
Model connections and answer settings: [`docs/MODEL-SETTINGS.md`](docs/MODEL-SETTINGS.md).  
OCR setup: [`docs/OCR-SETUP.md`](docs/OCR-SETUP.md).  
Science check contract: [`docs/SCIENCE-CHECK-CONTRACT.md`](docs/SCIENCE-CHECK-CONTRACT.md).  
Research-for-innovation orchestrator: [`docs/ORCHESTRATOR-RESEARCH-INNOVATION.md`](docs/ORCHESTRATOR-RESEARCH-INNOVATION.md).  
Local science orchestrator: [`docs/ORCHESTRATOR-LOCAL-SCIENCE.md`](docs/ORCHESTRATOR-LOCAL-SCIENCE.md).

---

## Settings overview

- **Connections** — Anthropic, OpenAI, Gemini, Hugging Face, Ollama, Guidance AI (company), or another OpenAI-compatible server. A saved key is never shown
- **Model A / Model B / optional Model C** — each slot picks a connection and model, plus effort, output size, and (for Ollama) context size. Research, Red-team, Blog, and Summarize can switch which two slots fill the A/B roles. Discuss and Edit selection can ask Model C when it is enabled
- **Answers** — temperature per activity. The preview shows what the chosen model will actually receive
- **Max input characters** — budget for Research / Red-team / Combine AI (and Summarize chunking). Local slots may use a smaller budget so the model receives the whole text
- **Library root** — default `%AppData%\Folio\Library`, or a custom folder
- **Web search** — on by default. Tavily / Brave when keyed; falls back to the other key, then keyless DuckDuckGo and Wikipedia when a provider fails or has no key. **Both** also searches scholarly articles (DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, arXiv). Choose **Articles** in the provider list to search those indexes only. Used by Research, Red-team, the innovation modes, Discuss, Blog post, Edit selection, and Search links. Untick it per session if you do not want it
- **OCR** — optional keys in `settings.json`: `OcrLanguages` (default `nld+eng`), `OcrEngine` (`auto`, `ocrmypdf`, `marker`, `ollama`), `OllamaUrl`, `OllamaVisionModel` (default `qwen2.5vl:7b`), `OcrmypdfPath`, `MarkerPath`, `OcrTessdataPath`. Folio profiles each scanned PDF and picks the engine and settings itself. See [docs/OCR-SETUP.md](docs/OCR-SETUP.md)

Keys can be stored via Windows DPAPI in Settings, or supplied as environment variables (`TAVILY_API_KEY`, `BRAVE_API_KEY`, and your provider keys as configured in-app).

---

## License

All rights reserved unless a license file is added to this repository. Contact the maintainer if you need redistributable terms.
