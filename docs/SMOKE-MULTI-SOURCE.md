# Smoke checklist — multi-source ingest (M1–M4)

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
| 11 | Summarize current tab (MD or imported doc) | Notes tab with summary (and verification if Model B runs) | |
| 12 | Summarize oversized input (lower **Max input chars** in Settings, or use a long doc) | Progress/status shows **chunked map-reduce**; final summary still produced | |
| 13 | Convert the summary notes tab (e.g. to DOCX/PDF) | Existing Convert still works | |

## Library + optional web search

| # | Step | Expected | Pass? |
|---|---|---|---|
| 14 | File → Library… → New project → Add file / Add current tab to project | Project lists items; open item opens a tab | |
| 15 | Research with **Library…** attach (project or subset) | Status shows library included; notes mention library context | |
| 16 | Research/Red-team with **Include web search** (Tavily and/or Brave keys in Settings) | Status shows search ran; notes can cite result URLs | |
| 17 | Settings → custom library root, then open Library | Uses the chosen folder; Reset restores AppData default | |
| 18 | File → Guidance, rules, and moral… | FOLIO.md / RULES.md / MORAL.md / Folio skills open; Save keeps edits | |
| 19 | Add related items in two projects, then File → Geometric memory… | Both items appear as nodes; neighbours can cross projects | |
| 20 | Research / Red-team with default Guidance + Memory checks | Status mentions guidance and memory; notes record that they were included |
| 21 | Research a philosophy text, then a warehouse/logistics text | Philosophy reuses the seed skill. Unknown subject asks Model A to generate a skill; review it, then Start again. Moral stays visible | |

## Sign-off

| | |
|---|---|
| Date | |
| Build / branch | |
| Tester | |
| Notes | |
