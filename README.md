# Folio

**Folio** is a Windows Markdown workspace for serious research.

Open sources, edit with a live preview, import documents and URLs, then run dual-model **research**, **red-team**, and **summarize** sessions. Keep work organized in **library projects** with linked folders and a compact `agent.json` handoff so the next person—or agent—can continue without re-reading everything.

---

## What it does

| Capability | Description |
|---|---|
| **Edit & preview** | Side-by-side Markdown editor and WebView2 preview |
| **Import** | Local `.md`, `.docx`, text-layer `.pdf`; public HTML URLs; YouTube when captions/transcripts are available |
| **Combine** | Merge multiple documents into one Markdown tab |
| **Research** | Model A investigates; Model B verifies and extends |
| **Red-team** | Dual-model critique of a document or research dossier |
| **Summarize** | Map-reduce summarization for long inputs; optional verification |
| **Library projects** | Catalog of Markdown copies, optional linked workspace under Documents, provenance + `agent.json` |
| **Geometric memory** | Cross-project term-space index that grows as library items are added; nearby notes can assist Research and Red-team |
| **Global guidance** | Shared `FOLIO.md`, `RULES.md`, and `MORAL.md` (compass, not a fuse) loaded into Research and Red-team |
| **Convert / export** | Pandoc / Edge-based export when available |

Explicit product limits (OCR off, YouTube without captions blocked, etc.) are documented in [`docs/LIMITATIONS.md`](docs/LIMITATIONS.md).

---

## Requirements

- **Windows** 10/11 (x64)
- **[.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)** (for framework-dependent builds)
- Optional: [Pandoc](https://pandoc.org/) for richer DOCX/export paths
- Optional: Anthropic and/or OpenAI API keys for AI features
- Optional: Tavily and/or Brave Search keys for web-assisted research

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

1. Publish self-contained as noted in [`installer/Folio.iss`](installer/Folio.iss)
2. Compile with Inno Setup (`ISCC installer/Folio.iss`)

---

## Quick start

1. Launch **Folio** → **New Markdown file** or **Open**.
2. Open **Edit → Settings…** and configure Model A / Model B API keys.
3. Use **File → Research…**, **Red-team…**, or **Summarize…** on the current tab.
4. Open **File → Library…** to create a project, **Link folder…** to a Documents path, and save notes back into the project.
5. Open **File → Guidance, rules, and moral…** to edit the shared compass. **File → Geometric memory…** shows the cross-project map.
6. **Save** / **Save As** can register the file into a library project and write into its linked workspace.

### Library & agents

Each project keeps a catalog under `%AppData%\Folio\Library` (or a custom library root in Settings). When a working folder is linked, Folio syncs:

- `agent.json` — compact index (read this first)
- `provenance.jsonl` — append-only creation history
- `folio-project.json` — link back to the library project id

Do **not** dump every Markdown file into an agent prompt. Prefer `agent.json`, then open only the focus item ids you need.

The library root also keeps a common memory and a shared compass:

- `memory/memory.json` and `memory/brief.md` — geometric memory across projects
- `guidance/FOLIO.md` — global instruction
- `guidance/RULES.md` — standing rules
- `guidance/MORAL.md` — ethics compass, after [Een zekering, geen geweten](https://juliuskeijzer.nl/een-zekering-geen-geweten/)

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

---

## Settings overview

- **Model A / Model B** — independent provider + model slots (Anthropic / OpenAI)
- **Max input characters** — budget for Research / Red-team / Combine AI (and Summarize chunking)
- **Library root** — default `%AppData%\Folio\Library`, or a custom folder
- **Web search** — optional Tavily / Brave for Research and Red-team

Keys can be stored via Windows DPAPI in Settings, or supplied as environment variables (`TAVILY_API_KEY`, `BRAVE_API_KEY`, and your provider keys as configured in-app).

---

## License

All rights reserved unless a license file is added to this repository. Contact the maintainer if you need redistributable terms.
