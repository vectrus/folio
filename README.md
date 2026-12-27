<h1 align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/banner-dark-still.svg">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/banner-light-still.svg">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/banner-dark.svg">
  <img src="assets/readme/banner-light.svg" alt="Folio. Research you can still stand behind." width="100%">
</picture>
</h1>

<p align="center">
  <a href="#what-you-can-do"><b>What you can do</b></a> &nbsp;·&nbsp;
  <a href="#install"><b>Install</b></a> &nbsp;·&nbsp;
  <a href="#quick-start"><b>Quick start</b></a> &nbsp;·&nbsp;
  <a href="#all-features"><b>All features</b></a> &nbsp;·&nbsp;
  <a href="#guides"><b>Guides</b></a> &nbsp;·&nbsp;
  <a href="#how-geometric-memory-works"><b>Memory</b></a> &nbsp;·&nbsp;
  <a href="#library--agents"><b>Library on disk</b></a> &nbsp;·&nbsp;
  <a href="#settings-overview"><b>Settings</b></a> &nbsp;·&nbsp;
  <a href="#development"><b>Development</b></a>
</p>

Folio is a Windows workspace for research you can still stand behind.

Made by [Julius Keijzer](https://juliuskeijzer.nl). Notes on software, AI, and how the work is done live at [juliuskeijzer.nl](https://juliuskeijzer.nl) and in the [notes](https://juliuskeijzer.nl/blog/).

You write in Markdown, keep the sources with the text, and ask for a second look only when you want one. Two models can research a question, check a draft, or argue with it. A third model is optional. Nothing starts until you press Start. You stay the author.

<details>
<summary><b>The idea behind Folio</b></summary>

Open a Markdown file, a Word document, a PDF, a web page, or a YouTube transcript. The editor sits beside a live preview. Import rebuilds PDF text from the page itself, including files that have no space characters. Scanned PDFs can be read with optional OCR.

When the document is ready, Research, Red-team, Discuss, Summarize, and Blog post wait for you. One model investigates or writes. The other checks. You can keep editing while you talk about a passage, rewrite a selection as a draft you accept, or check a number on this computer with no model and no web search.

Work stays in library projects. Geometric memory finds related passages by shared words, on your computer, and shows them on a map. Guidance, rules, and a moral compass travel with every session. The next person, or an agent, can continue from a short `agent.json` instead of rereading everything.

Folio keeps a moral compass in every session, and a person still starts the round. That stance is written up on [juliuskeijzer.nl](https://juliuskeijzer.nl): [Een zekering, geen geweten](https://juliuskeijzer.nl/een-zekering-geen-geweten/), and the notes on [retrieval and memory](https://juliuskeijzer.nl/ai-assistent-rag-bedrijfsgegevens-integratie/).

</details>

## See it work

<a href="assets/readme/tour.webp">
<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/tour-still.webp">
  <img src="assets/readme/tour.webp" alt="A tour of five Folio windows: write, research, check science, library, and memory" width="100%">
</picture>
</a>

<p align="center"><sub>Real windows with an invented sample library. The model answers were written for the picture.</sub></p>

### One round, two models, your decision

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/round-dark.svg">
  <img src="assets/readme/round-light.svg" alt="Your document goes to Model A, which investigates. Model B checks the result. You decide what stays." width="100%">
</picture>

Nothing starts until you press Start, and nothing replaces your text until you accept it.

---

## What you can do

| You want to | Use |
|---|---|
| Write and see the result at once | Markdown editor with a live preview |
| Read a PDF, Word file, web page, or YouTube transcript | **Open** or import. It becomes Markdown |
| Investigate a subject with sources | **Research**: one model investigates, the other checks |
| Find the weak spots in a text | **Red-team** and **Contradiction hunt** |
| Talk about a document or change one passage | **Discuss** and **Edit selection with AI** |
| Check a number, unit, or formula | **Check science**, without a model |
| Write an article in your own voice | **Blog post**. Folio never publishes it |
| Find your earlier work again | **Library** and **Geometric memory** |

<table>
<tr>
<td width="50%"><a href="assets/readme/editor.webp"><img src="assets/readme/editor.webp" alt="Markdown editor with the live preview beside it"></a><br><b>Write</b><br>Markdown on the left, the result on the right.</td>
<td width="50%"><a href="assets/readme/research.webp"><img src="assets/readme/research.webp" alt="Research window with the results of Model A and Model B"></a><br><b>Research</b><br>What is known, what is uncertain, and what is too strong.</td>
</tr>
<tr>
<td width="50%"><a href="assets/readme/science.webp"><img src="assets/readme/science.webp" alt="Check science report: four claims agree and one disagrees"></a><br><b>Check science</b><br>Finds the wrong number without asking a model.</td>
<td width="50%"><a href="assets/readme/library.webp"><img src="assets/readme/library.webp" alt="Library window with the folders on disk"></a><br><b>Library</b><br>The same folders in Folio as on your disk.</td>
</tr>
</table>

Models can run online or on your own computer with Ollama. Without a model you can still write, import, search your library, and check science.

---

## Install

You need **Windows** 10 or 11 (x64). To build Folio yourself, you also need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```bash
git clone https://github.com/vectrus/folio.git
cd folio
dotnet build Folio.sln -c Release
dotnet run --project src/Folio.App -c Release
```

<details>
<summary><b>Requirements and optional programs</b></summary>

- **Windows** 10/11 (x64)
- **[.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)** (for framework-dependent builds)
- Optional: [Pandoc](https://pandoc.org/) for richer DOCX/export paths
- Optional: Anthropic, OpenAI, Gemini, Hugging Face, Guidance AI (company), another OpenAI-compatible server, or local Ollama for AI features (Model A, Model B, and optional Model C)
- Optional: Tavily and/or Brave Search keys (web search also works without keys through DuckDuckGo, Wikipedia, and scholarly article indexes such as DOAJ), and a free OpenAlex key for more article searches a day
- Optional: [OCRmyPDF](https://ocrmypdf.readthedocs.io/), Tesseract, and Ghostscript for scanned PDFs — see **Help → Setup check** in Folio

</details>

<details>
<summary><b>Publish a local executable</b></summary>

```bash
dotnet publish src/Folio.App/Folio.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/release-win-x64
```

Run `artifacts/release-win-x64/Folio.exe` (requires the .NET 9 Desktop Runtime).

</details>

<details>
<summary><b>Make an installer</b></summary>

If you use the Inno Setup script:

```bash
dotnet publish src/Folio.App/Folio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64
ISCC installer/Folio.iss
```

The setup file is written to `dist/Folio-Setup-1.4.0.exe`.

</details>

---

## Quick start

1. Start **Folio** and choose **New Markdown file** or **Open**.
2. To use AI, open **Edit → Settings…**, add a key or a local Ollama address under **Connections**, and choose your models under **Models**.
3. Pick an action in the sidebar, such as **Research**, **Discuss**, or **Summarize**. Opening a window starts nothing; you press the button.
4. Read the result, edit it, and save it to a project in your **Library**.

Press **F1** in any window for the matching help page.

<details>
<summary><b>The full walk-through, step by step</b></summary>

1. Launch **Folio** → **New Markdown file** or **Open**.
2. Open **Edit → Settings…**. On **Connections**, add keys or a local Ollama address. On **Models**, pick the connection and model for A / B, and tick **Add a third model (Model C)** if you want to switch models, for example Research with one pair and Red-team with another. **Answers** sets temperature per activity and shows what will be sent.
3. Use **File → Quick note…** (or **Ctrl+Shift+N**) to jot an article idea. Later open **Research → Blog post…** and choose **Saved note…**, or press **Use as article idea** on the note. Use **Research → Research document…**, **Continue previous research…**, **Red-team…**, **Gap map…**, **Prior art…**, **Contradiction hunt…**, **Cross-project transfer…**, **Hypothesis sheet…**, **Synthesis draft…**, **Summarize…**, **Discuss document…**, or **Blog post…** on the current tab. The sidebar offers the same common actions. A round can be stopped with **Stop** without closing the window. Blog post can also start from a brief when the tab is empty. In Research or Blog, add library documents, files, URLs, pasted text or Markdown, memory hits, or searched links before or during the session.
   To change just one passage: select it, **right-click → Edit selection with AI…**, choose Model A, B, or C, say what should change, and press **Rewrite**. Review the draft, optionally **Research** or **Red-team** it, rewrite again, then **Accept and replace selection**. Nothing changes until you accept.
   To check a calculation, a unit, a named constant, or a known formula: select it, **right-click → Check science…** (or **Ctrl+Shift+K**). Folio writes a local report. Copy it, open it as a notes tab, or insert it below the paragraph after you confirm. In Research and Blog post, **Add → Check science…** shows the report first; **Add as session source** lets the models read it. Press **F1** in any window for the matching help page.
4. In Research, Red-team, or an innovation mode, pick the **Primary** and **Partner** model slots, check the **Folio skill** line, then press **Start**. Summarize uses **Summarize** and **Fact-check** slots; Blog post needs only a **Writer**, and the second model is optional. Research can use one pair and Red-team another. Open **Folio skill…** to view or edit the method. If no stored skill fits, the session Primary slot first writes one for you to review; press Start again for the round. Follow-up buttons need a typed question.
5. Open **Library → Library…** to see your library folder, create a folder for a project, and save notes into it. Files that you put there with Explorer appear as well. Drag a document to another folder to move it.
6. Open **Library → Guidance, rules, and moral…** to edit the shared compass and Folio skills. **Library → Geometric memory…** shows the cross-project 3D map. Drag to rotate, scroll to zoom, and open **Analyze memory…** for a local report. Research and Blog can open the same map and add selected nodes to the session.
7. **Save** / **Save As** can put the file in a library project, which is a folder on disk.

</details>

---

## All features

Click a line with a ▸ to open it.

<details>
<summary><b>Write and import</b></summary>

| Feature | What it does |
|---|---|
| **Edit & preview** | Side-by-side Markdown editor and WebView2 preview |
| **Import** | Local `.md`, `.docx`, `.pdf` (scanned PDFs through optional OCR); public HTML URLs; YouTube when captions/transcripts are available. Text-layer PDFs rebuild words, paragraphs, headings, lists, and contents entries from letter positions, so PDFs without space characters (LaTeX, InDesign) read normally. Page numbers and repeated running heads are left out |
| **OCR (optional)** | Image-only PDFs are OCR'd on import when OCRmyPDF and Tesseract are installed (best quality with `tessdata_best`). Folio profiles each PDF and chooses settings (optionally a local Ollama vision model or the Marker/Surya engine for hard layouts). With the Ollama engine, figures and photos are cropped from the scan and linked in the text (saved next to the `.md` on Save As). Output is marked as OCR; the original is never changed |
| **Combine** | Merge multiple documents into one Markdown tab. Optional AI coherence can use Model A, B, or C |
| **Edit selection with AI** | Select text, then right-click (or Edit menu, Ctrl+Shift+E) to rewrite it with Model A, Model B, or optional Model C from your instructions and context. You get an editable draft beside the original and must accept it; Ctrl+Z undoes it. The same dialog can **Research** (Ctrl+Shift+R) or **Red-team** (Ctrl+Shift+T) the selection or your draft, with web search, and feed those notes into the next rewrite. Opening it starts nothing |
| **Convert / export** | Pandoc / Edge-based export when available |

</details>

<details>
<summary><b>Research and check</b></summary>

| Feature | What it does |
|---|---|
| **Research** | After **Start research round**, the Primary slot investigates the subject; the Partner slot verifies and extends. Defaults are A then B. The Research window keeps the chat on the left and Model A / Model B results on the right. You can edit those results, select a passage, and add it to the chat. Notes keep facts, method limits, competing interpretations, and open questions, including your edits. Add library documents, files, URLs, pasted text or Markdown, memory hits, and links in the Research window so the agents can read them. **Save to library** keeps the original document, used sources, notes, and further-reading links in one project. Sources from a private project stay in their own project. **Continue previous research** reopens that dossier so you can continue or expand, including library research saved as ordinary source files. It brings back the opened document, the original source, mentioned books and articles, earlier files, and links. The library list keeps those original documents. Saving after continue updates the existing notes in that same project. Before Start, paste Markdown in the research area; that paste becomes a session source |
| **Red-team** | Dual-model critique of a document or research dossier, using the active Folio skill’s red-team angle. Pick Primary and Partner slots before Start |
| **Summarize** | Pick the Summarize and Fact-check slots (A then B by default). Map-reduce summarization for long inputs; the Fact-check slot verifies the summary. A summary saved to the library records which library document it came from. `MORAL.md` is attached |
| **Discuss** | Chat with Model A, Model B, optional Model C, or both A and B about the current tab, another open tab, research notes, an ingested document, or a library item. Quote a passage, keep editing, insert a reply, and save discussion notes. Opening Discuss starts nothing |
| **Check science** | Select a sentence, then right-click (or Edit menu, Ctrl+Shift+K). Folio checks numbers, units, named constants, and known formulas on your computer. No model, no web search, no tokens. You see what agrees, what disagrees, and what was not checked. Copy the report, open it as a notes tab, or insert it below the paragraph after a confirmation; Ctrl+Z undoes that. The same button sits in the Research results, in Discuss, and in a blog draft. In Research and Blog post, **Add → Check science…** shows the report first, and **Add as session source** lets the models read it instead of redoing the arithmetic. **Research the unchecked claims…** opens Research selection with the remaining claims filled in; it waits for your click |
| **Web search** | On by default in Research, Red-team, the innovation modes, Discuss, Blog post, and Edit selection. Tavily and Brave when keyed; if a provider fails, returns nothing, or has no key, Folio falls back to the other key, then keyless DuckDuckGo, Wikipedia (English and Dutch), and Wikiquote. **Both** also searches scholarly articles in DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, and arXiv, and Wikiquote when you look for a quote. Choose **Articles** to search those indexes only, or **Books** to read books. Models may cite only URLs that were provided |
| **Books** | Choose **Books** as the search provider, or use **Find a source or solution** in Blog post. Folio reads the books that fit and gives the passages with title, author, translator, edition, and link. **Project Gutenberg**: older books in many languages. **DBNL**: about 3,500 Dutch books and magazines, mostly from before 1886, in old or new spelling. **Wikisource**: original texts in your language and in English. **OAPEN**: scholarly books that are free to read. All but Wikisource are searched in a catalogue on your computer, so only the names of the books that Folio reads go out. Rights differ, and Folio shows them with each book |
| **Folio skills** | Subject method chosen or generated before a research round. Facts, open discussion, and a red-team angle. Skills cannot override `MORAL.md` |

</details>

<details>
<summary><b>Find gaps and new ideas</b></summary>

| Feature | What it does |
|---|---|
| **Gap map** | Optional constraint brief, then Primary maps known facts, weak claims, missing evidence, unasked questions, and candidate gaps; Partner checks overclaim. Uses the same Primary/Partner slots as Research |
| **Prior art** | Primary lists earlier approaches only from sources that were actually provided; unknown stays unknown |
| **Contradiction hunt** | Primary lists claims that cannot all be true; Partner checks whether each conflict is real or a wording difference |
| **Cross-project transfer** | Primary proposes ideas from geometric-memory neighbours (nearby, not proven); Partner attacks weak transfers |
| **Hypothesis sheet** | Primary writes 3–5 labelled hypotheses with a next check; Partner attacks the weakest. You keep, kill, or rewrite |
| **Synthesis draft** | After research work, Primary writes one Markdown proposal with provenance; Partner fact-checks. The draft is not a decision |

</details>

<details>
<summary><b>Articles and your own voice</b></summary>

| Feature | What it does |
|---|---|
| **Quick note** | Jot a short thought without opening a document. Folio stores it in the **Article ideas** library project. Later, **Use as article idea** or **Blog post → Saved note…** fills the unpublished blog brief. Saving a note starts no model |
| **Blog post** | Human-started unpublished draft in the author's voice: readable for a philosopher, a physicist, and a reader with no prior knowledge. Named people are introduced. Sources stay linked. Opened on research notes, it already has the document, sources, and links that the research used; you can remove them or add more. If a personal example is missing, the draft asks the author. One model is enough; a second one is optional. You then edit the article, discuss it, and accept or reject each proposed change, or let the writer make a complete new version that you compare first. Four separate checks run as often as you want: facts, style, `MORAL.md`, and how you think. Nothing is published |
| **Articles** | Research, a discussion, or any other document can be the input for an article: **Write article…** in Research, Discuss, and the Library, or **Choose documents…** in Blog post. Drafts live in **Article drafts**. **Mark as published** records where and when, and moves the article to **Published articles**. **Library → Import published posts from my website…** adds the posts of your own site. Folio does not post it |
| **Style and voice** | Edit and save a voice profile per language, add your own texts as examples, and let a model suggest a profile from them. Record your own blogs passage by passage under **Settings → My voice**, with a check on the sound, and choose the best recording per language. Choose the microphone there, see the live level, adjust it, and make a test recording that is not kept. **Read aloud** speaks a text or selection in that voice through a [Chatterbox TTS Server](https://github.com/devnen/Chatterbox-TTS-Server) on the same computer, or with a Windows voice without one. Recordings are never sent to another computer, and the audio is marked as AI-made |

</details>

<details>
<summary><b>Library, memory, and privacy</b></summary>

| Feature | What it does |
|---|---|
| **Library projects** | The library is a folder on your disk: every folder is a project, every file an item, and a change on one side shows on the other. Provenance and `agent.json` per project |
| **Geometric memory** | Local term matching across projects, not understanding. The Memory window shows a rotatable 3D map; the lines carry the similarity, and the positions are an overview. Research receives the matching passage. Hide keeps the library item; Delete moves it to trash until you empty the trash. **Analyze memory…** reports themes, bridges, orphans, near-duplicates, and gaps without a model call. **Dream now** tests its own clean-up ideas and leaves a morning report; nothing is hidden until you accept it, and you can undo it. Every passage a session receives shows its dates, and you can mark an item as replaced by a newer one. Summaries, discussions, and articles get a label when a source changed or was removed after they were saved. Search memory and add notes, books, and links. Re-adding the same information reuses the stored copy. See [how it works](#how-geometric-memory-works) |
| **Privacy per project** | A library project can be open to every session, only to sessions that attach it, or only to models on this computer. Research does not copy sources out of a private project. For a tab with a document from a project for this computer only, Discuss and Blog post refuse online models; Research, Red-team, Summarize, and Edit selection do not recognise it. Each session names the services its text goes to |
| **Recovery** | Unsaved tabs and AI rounds survive a crash. Deleted projects and replaced versions go to the trash |
| **Global guidance** | Shared `FOLIO.md`, `RULES.md`, and `MORAL.md` (a compass, not a lock). `MORAL.md` is always sent in full. Moral stays on for Research, Red-team, innovation modes, Summarize, Discuss, and Blog post |
| **Help and setup check** | **Help** menu or **F1**. Offline pages on importing, OCR, local Ollama, models, and shortcuts. **Setup check** shows which optional programs are installed, with an install command and download page for the rest. The installer shows the same overview in short |

</details>

---

## Guides

### Research, red-team, innovation modes, and Folio skills

<details>
<summary><b>Start a round and ask follow-up questions</b></summary>

Research, Red-team, and the innovation modes wait for **Start**. Pick **Primary** and **Partner** first if you want slots other than A and B. After the opening round, **Ask A**, **Ask B**, and **Ask both** still name the two session roles, even when those roles are filled by other slots. Those buttons need a typed question. Empty follow-up starts nothing. In Research and the innovation modes, Model A and Model B results stay on the right; edit them if needed, select a passage, and use **Add selection to chat**. `MORAL.md` stays on. A Folio skill cannot override the moral compass.

</details>

<details>
<summary><b>Discuss a document</b></summary>

**Discuss** opens a chat beside the editor. It does not call a model until you type a question and press **Send**, **Ask A**, **Ask B**, **Ask C** (when Model C is enabled), or **Ask both**. The source can be the current tab, another open tab, or a library item. **Quote selection** asks about one passage. You can keep editing the document, insert the last reply into the current tab, and save the discussion as notes. Empty send starts nothing.

</details>

<details>
<summary><b>Save research and find its sources again</b></summary>

**Saving research.** The project gets the document you researched, your notes, and the sources. Save or continue the same session, and Folio updates that document; the earlier text goes to the trash. Another document gets its own item, also when it has the same title, such as "Untitled". Of a source from a private project, Folio keeps only the id, and **Continue previous research** reads it in its own project. Your notes can still repeat what such a source says, so save them in a private project too if that matters.

**Sources from research.** Research notes carry a line such as ``- Folio session: `1a2b3c4d5e6f7a8b` ``. Folio keeps the list of sources under that number in the `research-origins` folder of your library, so Blog post finds them again in an unsaved tab, in saved notes, and in a file you open later. Library documents are kept there as a link to the document, not as a copy. Older notes that only name their sources by id work as well, as long as those documents are still in the library. If you close unsaved notes without saving them, their list is removed. For notes from before this existed, Folio uses the saved research session if there is one. Otherwise the window says that it does not know the sources.

</details>

<details>
<summary><b>Folio skills: the method for a subject</b></summary>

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

</details>

### Blog post

<details>
<summary><b>Write, edit, and check an article</b></summary>

**Blog post** waits for **Start blog draft**. Opening the window starts nothing. To check a text that you wrote yourself, choose **Edit this text as the article**; that starts no model either. The voice profile follows the book and the published notes: first person, everyday analogies, named people introduced, sources linked, humble claims, humour that may ridicule the author. If you did not supply a personal example, the draft asks you instead of inventing one. The result is an unpublished draft. Empty follow-up starts nothing. `MORAL.md` stays on.

**Your library comes along.** When your research, your brief, or a question names a document in your library, Blog post adds it to **Sources**, also from another project. You see it in the list before you press Start, and a document that you remove stays away. Related passages come from memory. Clear **Use my library and memory** to switch both off for later questions. Private projects are left out.

**Your published posts count.** **Library → Import published posts from my website…** reads the sitemap and the feed of your site, shows the posts it found, and adds the ones you choose to **Published articles**, with their address, date, and language. Import again later to add only the new ones; what is in your library stays as it is. Research, Discuss, Red-team, Blog post, and memory search then find them like any other source, also when a post names no sources itself. The models are told that these are your own words, that they can link to them, and that they are not independent proof of a fact. A post and its translation take one place. Uncheck memory in a session to leave them out.

**After the draft** the article is on the left and yours to edit. On the right:

- **Discuss**: ask about the article or a selected passage. A model can propose changes. Each one shows the old and the new text, and your article changes only when you press **Accept**. Not quite right? **5 other versions** rewrites only that change, and **Use this** puts the version you choose in the article. Ctrl+Z undoes it.
- **A passage that occurs more than once**: Folio says how many times and asks above the article. **Change all** changes every one, and one Ctrl+Z undoes that. **One by one** selects each place and asks yes or no. If a passage has changed since the proposal, Folio selects the closest one; use it, select another piece, or ask for a new proposal.
- **Right-click a selected passage** in the article to discuss only that part, or to get five versions of it to choose from.
- **Checks**: each check reads the article as it is now, and you can run it again after every edit.

| Check | Compares your article with |
|---|---|
| Facts | The attached sources, the document you started from, and your published posts, which do not prove a fact |
| Style | Your voice profile, your own texts, and your published posts |
| Moral | `MORAL.md`, with your published posts as context |
| How I think | Your published posts, notes, articles, and discussions in memory and the library. Private projects and texts that a model made are left out |

Each remark names the passage in your article and quotes the text it rests on. Folio looks both quotes up and says so when one does not exist. A check that has nothing to compare with says that, and asks no model. The writer does the checks, or the second model if you chose one.

**A remark comes with help.** **Find a source or solution** under a remark about facts looks in your library and, when Web search is on, on the web and in books from Project Gutenberg, DBNL, Wikisource, and OAPEN. The search words go to the web search services and to Wikisource, without e-mail addresses and phone numbers. For the other books, Folio downloads the catalogues (6, 3, and up to 20 MB), searches them on this computer, and downloads the books that fit. DBNL does not allow programs on its website, so Folio reads [a copy of its public domain collection from 2024](https://huggingface.co/datasets/jvdgoltz/dbnl.org-dutch-public-domain), made by a private person. OAPEN is slow: a new book can take a minute or longer. The writer then proposes up to three solutions, with the source and the quote it rests on, and Folio checks that the quote is really there. A solution that you accept also adds its source to **Sources**. Other remarks have **Help me solve this**.

**Open points** brings together what the article still needs: remarks from the checks, questions that the draft asks you, and points that you add, also about a selected passage. You handle them one at a time, with the passage selected in the article, and see how many are left. Solve a point with a source, work your own answer into the text, save the answer for the next version, remove the passage, or set the point aside. If a search finds nothing, try other words. You can open every point again, and a point opens by itself when you undo its change. The points are saved with the article in your library, except when it uses material for models on this computer only.

**Rewrite the article…** makes a complete new version of the text as it is now, with your own edits in it. The writer also gets the open points, your answers and solutions with their sources, what you set aside, the changes you accepted and rejected, the discussion, your sources, library, and memory, your voice profile, and `MORAL.md`. The **New version** tab first shows what goes along, and offers to run checks that are missing or out of date; you can also go on without them. Type your answers to the questions that the draft asks: they go into the text, and the question disappears. What only you can answer stays a question.

The new version stands beside your text with the changes marked. Folio names the points that are still open, quotes and numbers that it cannot find in your material, and links that disappeared. Your text changes only when you press **Use this version**, and Ctrl+Z brings it back. **Keep my text** changes nothing.

</details>

### Check science

<details>
<summary><b>What it checks and what the results mean</b></summary>

**Check science** runs on the selected text. Opening the window starts nothing else. The bundled pack holds physical constants, SI units, common formulas, and mathematical identities, each with a source. Statuses are `agrees`, `rounded agreement`, `disagrees`, `unit mismatch`, `unknown constant or formula`, and `not checked locally`. A numerical check is not a proof. Claims that are not numbers stay `not checked locally`. **Research the unchecked claims…** opens Research selection with those claims filled in, and waits for your click.

</details>

### Sources and memory

In Research and Blog post, a model can get your material in two ways:

| | What the model gets | When to use it |
|---|---|---|
| **Source** | The text of the documents you add, and in Blog post also of library documents that your text names | The model has to read this document |
| **Memory** | Short passages from your library that match the subject | You want related work to come along by itself |

<details>
<summary><b>How to add sources, and how much fits</b></summary>

- **Library documents are in memory already**, unless you hide them from memory or limit who may read their project. You do not have to save them again.
- **Add → Add from library…** puts documents in the **Sources** list, where you can also remove them. Filter by project, or use **Select all**. In Research, a project that you attached or save to gets its own copy of these documents, except those from a private project. You can still add sources after the first round.
- **Keep new sources in memory** is for new files, links, and pasted text. Folio then stores them in the library as well, so later sessions find them.
- Sources may fill a third of **Max input characters** (Settings). If they do not all fit, they share that space: short ones stay whole, long ones keep their first part, and Folio says how many were shortened. Choose fewer sources or raise the limit to give the models more.

</details>

---

## How geometric memory works

<img src="assets/readme/memory-map.webp" alt="The 3D memory map turning, with related documents joined by lines" width="380" align="right">

Geometric memory finds passages in your library that belong with what you are working on. It runs on your computer and uses no model, no embedding service, and no network. It compares **words, not meaning**: a Dutch and an English text about the same subject only meet through words they share.

<br clear="right">

```mermaid
flowchart TD
    A[Library items] --> B[Split into passages, count and weigh the words]
    B --> C[(memory.json)]
    Q[Your question or document] --> D[Score the items that share a word]
    C --> D
    D --> E{Any strong hit?}
    E -- no --> N[Nothing is added]
    E -- yes --> F[Drop weak hits, group near-duplicates]
    F --> G[Add close neighbours, put replacements first]
    G --> H[Up to 6 passages with dates and origin]
```

<details>
<summary><b>What "geometric" means</b></summary>

"Geometric" means that every text is treated as an arrow in a space with one direction per word. Two texts that use the same telling words point the same way. The angle between them is their similarity, from 0 (no words in common) to 1 (the same words in the same proportions).

</details>

<details>
<summary><b>From library item to memory</b></summary>

Every library item takes part, except items you hid from memory. A PDF or Word file that you put in the library folder yourself takes part after you open it in Folio once, because only then does Folio read its text. A link to an item in another project does not count twice.

- **Words.** Folio ignores capitals and accents, so `Café` and `cafe` are the same word. It skips common Dutch and English words, words of one or two letters, and bare numbers. Words from the title count 2.4 times and words in headings 2.2 times. Web-shop and menu words such as `cart` and `login` count for only 0.18.
- **Rare words weigh more.** A word that occurs in few items says more about the subject than one that occurs everywhere. This is known as TF-IDF.
- **One profile per item.** An item keeps its 80 most telling words. These decide its neighbours and its place on the map.
- **Passages.** The text is also split at headings into passages of about 1,200 characters, and a passage keeps all its words. That way a detail deep inside a book can still be found.
- **Neighbours.** Each item remembers the 8 items closest to it.

Before each search, Folio checks whether library files changed, also outside Folio. New and changed items are read again; the rest is reused.

</details>

<details>
<summary><b>From question to hits</b></summary>

1. **Shorten long questions.** In a session, the question can be a whole document. Above 1,600 characters, only its three most distinctive passages are used.
2. **Score.** Each item that shares a word with the question gets a score from 0 to 1. Half is the angle described above. The other half is BM25, a common search formula that suits short questions better. The best passage largely decides the score. An item whose title you name in a message gets at least 0.42.
3. **Is there an answer at all?** At least one hit must contain 35% of the question's word weight, or share 3 different words with it, or be named by its title. Otherwise memory returns nothing.
4. **Drop weak hits.** Hits below one eighth of the best score are left out.
5. **Group near-duplicates.** Texts that are at least 0.90 alike share one place, and the hit names the other copies. Texts that differ in a number or a word such as "not" stay apart: "85 euro" and "110 euro" are two answers.
6. **Prefer originals.** When two scores are nearly equal (within 0.03), your original source goes before a text that a model made.
7. **Add neighbours.** If there is room, neighbours of the best three hits are added when they are at least 0.15 alike. They are marked as "not a direct match".
8. **Put replacements first.** If you marked an item as replaced, the newer one goes before it, even if only the old one matched.

A session gets at most 6 hits. Searching in the Memory window skips steps 3, 4, 5, and 8 and shows more, because there you judge the list yourself.

</details>

<details>
<summary><b>What the model receives</b></summary>

For the question `hourly rate workshops`, a small library gives this (shortened):

```text
Cross-project neighbors from Folio geometric memory.
Use these as supporting context; do not treat proximity as proof.
Dates say when an item was added or changed in Folio, not when its text was written. Newer does not mean right.

### Hourly rate (Note) · Studio
- Date: added 2024-01-08
- Age: "Rates for this year" is about the same subject and is newer (added 2026-01-05).
- Similarity: 0.745
- Origin: source (Note, user)
- Shared terms: hourly, rate, workshops

The hourly rate for workshops is 85 euro, travel included. Invoice workshops at this hourly rate.
```

The older note comes first here because it matches the words better. **Age alone never changes the order**: an old book is not a stale book. The model does see both dates, and you can mark the old note as replaced.

A summary, discussion, or article also says so when a source changed or was removed after it was saved. Folio compares the source with its text at that moment, and for a summary with the text that was summarized.

</details>

<details>
<summary><b>The map</b></summary>

The Memory window draws the same data in 3D. Positions are an overview, because many word directions have to fit into three. **The lines carry the similarity.** An item has at most 6 similarity lines, each for a similarity of 0.08 or more. Other lines show that an item was made from another one, or that two items are linked. Groups of connected items form a theme, named after their three most telling words.

</details>

<details>
<summary><b>Keeping it tidy</b></summary>

- **Hide from memory** takes an item out of memory and keeps it in the library. **Delete** moves it to the trash.
- **Replaced by a newer item…** (right-click an item) puts the newer one first in sessions.
- **Analyze memory…** reports themes, bridges between projects, items without connections, near-duplicates, and gaps.
- **Dream now** looks for near-duplicates, replaced items, empty items, and web-shop text. It then asks memory questions made from your own sentences, with and without those items, and drops suggestions that would cost an answer. Nothing is hidden until you accept it.

</details>

<details>
<summary><b>Privacy</b></summary>

- The index is one readable file on your computer. It holds titles, short descriptions, and words from **all** projects, private ones included. When you hide or delete an item it leaves the index, but the previous version stays in `memory.json.bak` until the next change.
- **Passages that match are sent to the models in your session**, together with the title and project name. If those are online models, that text leaves your computer. Turn off **Include geometric memory** (in Blog post: **Use my library and memory**) to prevent this.
- Projects that you set to private are never added to a session by memory itself, and `brief.md` does not name them. You can still add their items yourself.

</details>

<details>
<summary><b>Limits and measurements</b></summary>

- Nearby is not proven. A high similarity means shared words, not agreement or truth.
- Synonyms and translations are missed, unless other words match.
- A long text nearly always shares three words with something, so weak hits remain possible there.
- In a test set of 29 questions, a right document was always on top, and 96% of the right documents were in the first five. Such a small set says little about your own library.

</details>

<details>
<summary><b>In the code</b></summary>

All files are in [`src/Folio.App/Library`](src/Folio.App/Library).

| File | What it does |
|---|---|
| [`GeometricMemoryMath.cs`](src/Folio.App/Library/GeometricMemoryMath.cs) | Words, weights, and the angle between texts |
| [`GeometricMemoryPassages.cs`](src/Folio.App/Library/GeometricMemoryPassages.cs) | Splits texts and shortens long questions |
| [`GeometricMemoryRanking.cs`](src/Folio.App/Library/GeometricMemoryRanking.cs) | BM25 and the combined score |
| [`GeometricMemorySelection.cs`](src/Folio.App/Library/GeometricMemorySelection.cs) | When a hit is strong enough |
| [`GeometricMemoryTime.cs`](src/Folio.App/Library/GeometricMemoryTime.cs) | Dates and replaced items |
| [`DerivedSources.cs`](src/Folio.App/Library/DerivedSources.cs) | Notices changed and removed sources |
| [`GeometricMemoryStore.cs`](src/Folio.App/Library/GeometricMemoryStore.cs) | Keeps the index up to date and answers questions |
| [`GeometricMemoryLayout.cs`](src/Folio.App/Library/GeometricMemoryLayout.cs) | Positions, lines, and themes for the map |
| [`GeometricMemoryAnalyzer.cs`](src/Folio.App/Library/GeometricMemoryAnalyzer.cs) | Analyze memory |
| [`MemoryDream.cs`](src/Folio.App/Library/MemoryDream.cs) | Dream now |

</details>

---

## Library & agents

The library is a normal folder on your disk. What you change in Folio changes there, and the other way around.

<details>
<summary><b>Where it is, and which files Folio keeps in it</b></summary>

The library is a folder: `%AppData%\Folio\Library`, or a custom library root in Settings. Every folder in it is a project and keeps the same name in Folio. Folio's own records are in the hidden folder `.folio`. In each project folder it keeps these hidden files:

- `agent.json` — compact index (read this first)
- `provenance.jsonl` — append-only creation history
- `folio-project.json` — link back to the library project id

The first time Folio opens a library with the older layout, it moves its records from `projects` to `.folio`, after a full copy in `.folio/backups`. Files that you delete in Explorer go to the Windows Recycle Bin, not to Folio's trash.

</details>

<details>
<summary><b>For agents: what to read first</b></summary>

Do **not** dump every Markdown file into an agent prompt. Prefer `agent.json`, then open only the focus item ids you need.

</details>

<details>
<summary><b>Shared memory and guidance files</b></summary>

The library root also keeps a common memory and a shared compass:

- `research-origins/` — which sources each research session used, so Blog post can attach them. An article also keeps its open points here
- `memory/memory.json` and `memory/brief.md` — geometric memory across projects, including passage ranges used for retrieval
- `memory/dream.json` — suggestions you never want to see again, as ids only. It exists once you use that button
- `guidance/FOLIO.md` — global instruction
- `guidance/RULES.md` — standing rules
- `guidance/MORAL.md` — what the work serves and where it stops: understanding before output, traceable sources, the person as author, own voice only. An unedited older version is replaced on update; your own text stays
- `guidance/voice/` — your voice profile per language, and your own texts as examples of style
- `guidance/skills/` — Folio skills (`general-facts`, `philosophy`, `psychology`, `neuroscience`, `marketing-research`, `programming-technology`, `physics`, `history`, `law-policy`, `economics`, `design-hci`, `education`, `earth-climate`, `mathematics`, plus generated skills)

These guidance files give reasons. They are not a fuse. Human review remains the last layer.

Legacy **MDReader** AppData is copied into Folio on first launch (the old folder is not deleted).

</details>

---

## Settings overview

<details>
<summary><b>All settings</b></summary>

- **Connections** — Anthropic, OpenAI, Gemini, Hugging Face, Ollama, Guidance AI (company), or another OpenAI-compatible server. A saved key is never shown
- **Model A / Model B / optional Model C** — each slot picks a connection and model, plus effort, output size, and (for Ollama) context size. Research, Red-team, Blog, and Summarize can switch which two slots fill the A/B roles. Discuss and Edit selection can ask Model C when it is enabled
- **Answers** — temperature per activity. The preview shows what the chosen model will actually receive
- **Max input characters** — budget for Research / Red-team / Combine AI (and Summarize chunking). Local slots may use a smaller budget so the model receives the whole text
- **Library root** — default `%AppData%\Folio\Library`, or a custom folder
- **Web search** — on by default. Tavily / Brave when keyed; falls back to the other key, then keyless DuckDuckGo, Wikipedia, and Wikiquote when a provider fails or has no key. **Both** also searches scholarly articles (DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, arXiv). Choose **Articles** in the provider list to search those indexes only, or **Books** to read books; **Both** does not search books, because reading them takes longer. OpenAlex takes an optional free key (Settings, or `OPENALEX_API_KEY`). Used by Research, Red-team, the innovation modes, Discuss, Blog post, Edit selection, and Search links. Untick it per session if you do not want it
- **OCR** — optional keys in `settings.json`: `OcrLanguages` (default `nld+eng`), `OcrEngine` (`auto`, `ocrmypdf`, `marker`, `ollama`), `OllamaUrl`, `OllamaVisionModel` (default `qwen2.5vl:7b`), `OcrmypdfPath`, `MarkerPath`, `OcrTessdataPath`. Folio profiles each scanned PDF and picks the engine and settings itself. See **Help → Setup check** in Folio

Keys can be stored via Windows DPAPI in Settings, or supplied as environment variables (`TAVILY_API_KEY`, `BRAVE_API_KEY`, and your provider keys as configured in-app).

</details>

---

## Development

```bash
dotnet test Folio.sln -c Release
```

Solution: [`Folio.sln`](Folio.sln)  
App: [`src/Folio.App`](src/Folio.App)  
Tests: [`src/Folio.Tests`](src/Folio.Tests)

---

## Author

Folio is made by [Julius Keijzer](https://juliuskeijzer.nl).

- Site: [https://juliuskeijzer.nl](https://juliuskeijzer.nl)
- Notes: [https://juliuskeijzer.nl/blog/](https://juliuskeijzer.nl/blog/)
- Moral compass and AI: [Een zekering, geen geweten](https://juliuskeijzer.nl/een-zekering-geen-geweten/)

---

## License

All rights reserved unless a license file is added to this repository. For terms, write through [juliuskeijzer.nl](https://juliuskeijzer.nl).
