# Orchestrator prompt: Folio visual redesign

**How to use:** Commit the current work first. Then paste this entire document (or from "Parent agent instructions" downward) into a new Cursor Agent chat with the Folio workspace open. The parent agent owns sequencing. It must not skip phases or silently implement excluded items.

**Repo:** local clone of this repository (`mdreader` / Folio)
**App:** WPF .NET 9, `src/Folio.App`. This repo has no Docker or compose file and no database; do not add them.
**Test:** `dotnet test src/Folio.Tests/Folio.Tests.csproj -c Release --artifacts-path "$env:TEMP\folio-test"`. The separate output folder avoids file locks when Folio is open.
**Baseline when this plan was written (27 December 2026, with uncommitted work in the tree):** 340 tests passed, 0 failed.

## Goal

Folio does what it needs to do. Now it should also look and feel like a well-made Windows 11 app.

1. **Calm.** The document or the conversation gets the space. Setup steps aside.
2. **Obvious.** Each state of a window has one clear next step.
3. **Consistent.** One theme, and one colour per model role in every window.
4. **Unchanged underneath.** Every feature, shortcut, menu command, and safety rule still works.

**Scope: the whole app, in three parts.**

| Part | Milestones | Contents |
|---|---|---|
| 1 | P0 to P4 | Safety net, theme, main window, Research (including its six other modes), Blog |
| 2 | P5 and P6 | Memory, its three.js map, Analyze memory |
| 3 | P7 to P9 | Red-team, Discuss, Summarize, Library, Guidance, Settings, and all small dialogs |

P10 checks the whole. The app must be usable after every milestone, so the work can stop between parts.

**Watch out for G9.** `ORCHESTRATOR-GEOMETRIC-MEMORY.md` has an approved milestone G9 (local embeddings, "similar meaning" lines) that was not in the code on 27 December 2026. It touches the same map. Run it before or after this plan, never at the same time.

---

## The design

Interactive mockup: [`design/folio-fluent-mockup.html`](design/folio-fluent-mockup.html). The texts in it are examples.

| Screen | Image |
|---|---|
| Start | ![Start](design/folio-fluent-start.png) |
| Document | ![Document](design/folio-fluent-editor.png) |
| Research after a round | ![Research](design/folio-fluent-research.png) |
| Blog before a draft | ![Blog](design/folio-fluent-blog.png) |
| Memory, one item selected | ![Memory](design/folio-fluent-memory.png) |
| Analyze memory, one theme selected | ![Analyze memory](design/folio-fluent-analyze.png) |

The map in the mockup uses real coordinates and connections from an invented library of 24 documents. It is drawn on a plain canvas; the app keeps three.js. The near-duplicate pair is an example.

| Screen | Image |
|---|---|
| Red-team after the opening round | ![Red-team](design/folio-fluent-redteam.png) |
| Discuss with a quoted passage | ![Discuss](design/folio-fluent-discuss.png) |
| Summarize with a result | ![Summarize](design/folio-fluent-summarize.png) |
| Library, one item selected | ![Library](design/folio-fluent-library.png) |
| Guidance | ![Guidance](design/folio-fluent-guidance.png) |
| Settings | ![Settings](design/folio-fluent-settings.png) |
| Pattern for all small dialogs | ![Dialog](design/folio-fluent-dialog.png) |

The mockup shows direction, not every control. **Where mockup and inventory differ, the inventory below wins:** no function may disappear because the mockup does not show it. The preview pane keeps its current GitHub styling.

### Tokens

| Token | Value | Use |
|---|---|---|
| Canvas / surface / subtle | `#F3F4F6` / `#FFFFFF` / `#FAFAFA` | Window / panels / quiet areas |
| Line / strong line | `#E3E5E8` / `#C9CDD2` | Borders / lower edge of inputs |
| Ink / muted | `#1A2332` / `#5C6675` | Text / secondary text |
| Accent / hover | `#0F766E` / `#0B5F59` | The one primary action, focus, checks |
| Role A | `#FFF8E7` with `#7A4B00` | Primary, Writer, Model A |
| Role B | `#E8F4FC` with `#0B4F79` | Partner, Checker, Model B |
| Model C | `#F3ECFA` with `#5B3A8C` | Model C in Discuss |
| Person | `#EEF0F3` with ink | The user's own messages |
| Map background | `#FFFFFF` to `#E9EDF1`, radial | Memory map only |
| Map groups | `#0F766E` `#2B6CB0` `#B45309` `#BE3A63` `#5B3A8C` `#4D7C0F`, then `#5C6675` for all others | Projects or themes on the map. All have a contrast of at least 4.2 on the map background; 3 is the minimum for graphics |

Type: Segoe UI Variable, 14 for text, 12 for secondary text, 16 semibold for window headings, 36 for the start screen. Spacing in steps of 4. Corners: 4 for controls, 8 for panels. Icons: Segoe Fluent Icons, falling back to Segoe MDL2 Assets on Windows 10.

---

## What was found

Verified in code, or measured with a throwaway copy of the app.

| # | Finding | Evidence | Consequence |
|---|---|---|---|
| F1 | The window load tests open Research and Blog **without** `App.xaml`. A window that needs an application-level `StaticResource` then crashes | Measured: `Cannot find resource named 'PaperElevatedBrush'` | Each redesigned window must bring its own theme |
| F2 | Switching the whole app to the built-in Fluent theme, without Folio's own control styles, **clips text** in windows with fixed-height controls | Measured: 24 of 28 such controls in Blog, 25 of 27 in Research, 12 of 12 in Red-team, 14 of 16 in Settings | Theme per window, never through `App.xaml`. Remove fixed heights in the same step |
| F3 | Merging `PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml` in one window works with and without `App.xaml` | Measured | This is the chosen route. No new package |
| F4 | After that merge the window background is transparent | Measured | Set the background explicitly |
| F5 | Fluent takes the accent colour of Windows (blue on the maintainer's PC) | Seen in a rendered window | Override the accent brushes; check every state |
| F6 | The `Window` style in `App.xaml` never applies, because WPF does not pass an implicit `Window` style to subclasses | Measured: Segoe UI 12 on white, not Segoe UI Variable 13 on paper | Do not "fix" this globally; it would shift every other window |
| F7 | **Pressing Close during a round closes the window.** `Close_Click` means to cancel and stay open, but the button has `IsCancel="True"`, and WPF closes a modal window after the handler returns | Measured on a minimal modal window; confirm in Research and Blog. Red-team, Discuss, and Summarize have the same code | Separate Stop button, see below |
| F8 | White text on today's teal `#0D9488` has contrast 3.74. The minimum for normal text is 4.5 | Calculated. `#0F766E` gives 5.47; the role colours give at least 7.0 | Use the deeper teal |
| F9 | Model A is yellow in Research, Blog, and Discuss, but purple in Red-team. Purple means Model C in Discuss | `AppendTurn` in four windows | One shared palette |
| F10 | The source list is pushed to the right by its checkbox, which has no `DockPanel.Dock="Top"` | Seen in Research and Blog | Solved by the new layout |
| F11 | `MainWindow.xaml` uses `pack://application:,,,/app.ico`. That fails when another program hosts the window, such as a test | Measured | Use `/Folio;component/…` addresses |
| F12 | WebView2 draws on top of WPF content in the same area | Known WPF limitation | Nothing may slide over the preview. The sidebar takes its own space; menus are separate popups and are safe |
| F13 | The map gets 31% of the Memory window at its default size | Measured: 558 × 499 of 1180 × 760 | The map becomes the largest part |
| F14 | **2D shows the map from its edge**, so everything collapses into a stripe. The camera moves above the Y axis while the nodes lie in the XY plane | Rendered; `applyCamera` and `fitView` in `map.js` | Look straight at the XY plane in 2D |
| F15 | **Turning the map selects things by accident.** `pointermove` overwrites `lastX` and `lastY`, so `pointerup` never sees that the mouse moved | Measured: 6 of 12 drags ended in a selection | Remember the start position separately |
| F16 | Project colours cannot be told apart, and the legend shows names without colours | Rendered: three of four projects look pink | Fixed palette, legend with swatches |
| F17 | A selected line is not drawn differently, although the page receives `selectedEdgeKey`. All line types look the same. The map has no labels, and shows "fps" to the user | `map.js`, rendered | See P5 |
| F18 | After a search or analysis, the dimmed state stays until the user runs an empty search | Read in `ReloadAsync` and `ApplySearchFilterAsync` | Visible "Showing 10 of 24" with a clear button |
| F19 | Analyze memory is modal and covers the map, while it promises to highlight items there. It also analyzes on the UI thread | Rendered; `Analyze_Click`, `Reload` | It becomes a panel beside the map, and works in the background |
| F20 | Hide duplicate always hides the second item, without offering a choice | `MemoryAnalyzeWindow.Hide_Click` | A Hide button on each of the two |
| F21 | In the test library **every** item was reported as a bridge (24 of 24), because very weak neighbours count too | Measured | Show the strongest five first. Changing the analysis is separate work; report it, do not do it here |
| F22 | The same 24 documents gave 7 themes in one library and 4 in another. Only their random ids and dates differed | Measured | Do not present themes as facts. Changing the clustering is separate work |
| F23 | `GeometricMemoryG7Tests.MemoryWindow_AnalyzeButtonExists` reads `MemoryAnalyzeWindow.xaml` and expects three button texts | Test code | Update this one test on purpose in P6 |
| F24 | **Deleting a project is permanent.** `LibraryStore.DeleteProject` removes the folder from disk, while removing one item uses the trash. The confirmation does not say so | Read in code | P8 makes the text honest and moves the command away from harmless ones. Sending projects to the trash is a separate task that needs the maintainer's approval |
| F25 | Guidance: **Close throws away unsaved edits without asking**, while choosing another skill saves the edit silently | Read in `GuidanceWindow.xaml.cs` | P8: show unsaved changes, and ask on Close and Esc |
| F26 | Settings is 920 high and cannot be resized. A 1080p screen at 125% has 864, so the window does not fit, and Save is at the very end | Calculated from the XAML | Resizable, with Save always visible |
| F27 | In Library, Rename, Open item, and Remove do nothing, without a message, when nothing is selected | Read in code | Show those commands only where they apply |

---

## Parent agent instructions

You are the **parent orchestrator**. Implement **in order P0 → P10**. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (tests, screenshots, and the milestone acceptance).
2. Advance only when every **Acceptance (R*)** is met.
3. **Stop after P2, after P4, and after P6, and show the maintainer the screenshots.** Continue after approval. This is a matter of taste, and correcting it early is cheap. The maintainer commits at each stop.
4. Write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.

### Before you start

- Run `git status`. If there is uncommitted work, **stop and ask**. The maintainer commits it, not you.
- Create the branch `ui-fluent`. Do not commit or push unless asked.
- Do not run this at the same time as `ORCHESTRATOR-MODEL-PROVIDERS.md` or `ORCHESTRATOR-GEOMETRIC-MEMORY.md`. They change the same windows. If one of them has run since this plan, redo the inventory from the current code.

### Safety rules

- Never read, write, or delete the real `%AppData%\Folio` from new tests or screenshot tools. `AppSettings` has a fixed path; add an internal override first.
- Never delete a database, a library, or `settings.json`. This work needs no data migration.
- **Do not create `new App()` in a tool or test** and then run the dispatcher. That runs `OnStartup`: migration, single-instance check, main window, and entries in the real crash log. It happened while preparing this plan.
- No model calls and no paid requests. The maintainer starts live rounds.
- No keys, library titles, or personal text in screenshots. Use invented documents.

### Do not break

- Keep every `x:Name` and handler that code-behind uses. Move controls; do not rewrite their logic. A `Button` may become a `MenuItem` when only `Click` and `IsEnabled` are used.
- Services, prompts, stores, and models in `Ai/`, `Library/`, `Search/`, and `Ingest/` stay untouched. The one exception is the clear-highlight message in P6.
- Public window constructors and the `Prefill…` methods keep their signatures.
- Opening a window starts nothing. An empty follow-up starts nothing. A blog draft stays unpublished. `MORAL.md` stays on and visible in the context line.
- Status texts say "on the right" and "below". Keep results on the right and the ask box below, so those texts stay true.
- Check for existing helpers before adding new ones. Reuse `SessionWindowSupport` and `ModelPairUi`.

### Work split (if using subagents)

| Work | Prefer |
|---|---|
| Theme and shared session layout | `architect` |
| Implementation | `coder` |
| Inventory, load, keyboard, and screenshot checks | `tester` |
| Taste, go/no-go | parent, then the maintainer |

Work sequentially. P3 and P4 share pieces.

### Excluded

- The standard Windows message boxes. There are 125 calls; they stay as they are, apart from the project text in F24
- Trash for whole projects (F24)
- Until its own milestone, a window keeps its old look. That is accepted
- Changes to how memory is scored, clustered, laid out, or analyzed (F21, F22)
- Dark mode, Mica, custom title bar, animations beyond a short expand or collapse and a short camera move on the map
- New functions: recent files, search in the sidebar, view modes, streaming, remembering the panel state
- Changes to `Assets/template.html`; exports may depend on it
- New NuGet packages, and `ThemeMode`, which is still marked experimental in .NET 9

---

## Inventory: nothing may get lost

### Main window

| Today | New place |
|---|---|
| All five menus with all items | Stay, unchanged, including access keys and shortcut texts |
| New, Open, Note, Import, Combine, Blog | Sidebar, **Write** |
| Research, Red-team, Summarize, Discuss | Sidebar, **Investigate** |
| Gap map | Sidebar, **Gap map and more**: a menu with Gap map, Prior art, Contradiction hunt, Cross-project transfer, Hypothesis sheet, Synthesis draft, Continue previous research |
| Library, Memory, Guidance | Sidebar, **Knowledge** |
| Settings | Bottom of the sidebar |
| Save, Convert | Right of the document tabs. Hidden on the start screen; still in the menus |

### Research and Blog

R = Research, B = Blog.

| Today | New place |
|---|---|
| Add file, Add URL, Add text, Search memory, Memory map, Search links (R, B) | One **Add** menu in **Sources** |
| Library… (R, B), Continue… (R) | Same **Add** menu, below a separator |
| Source list, Remove, "Also save added sources to memory" (R, B) | **Sources**. Remove appears when something is selected; the Delete key does the same |
| Further reading: list, Open, Add as source, Remove, double-click (R, B) | **Further reading** |
| Primary and Partner (R), Writer and Checker (B) | **Models**, with A and B badges |
| Folio skill text and button (R) | **Folio skill** |
| Guidance and memory checkboxes (R, B) | **Context** |
| Web search checkbox, provider, queries (R, B) | **Web search** |
| Constraint brief, attached notes, Attach notes (R, per mode) | Centre, before the round, visible under the same conditions as today |
| Brief, examples, Saved note (B) | Centre, before the draft |
| Language, voice profile, Reset voice (B) | Centre, folded: **Language and voice** |
| Paste area, Add as source (R, B) | Centre, before the round. Open in Research, folded in Blog |
| Transcript (R, B) | Centre, after the round |
| Model A and B results, Add selection to chat, both splitters (R) | Right, as today |
| Header text and context line (R, B) | Window header. `ContextStatusText` must stay visible while its section is folded |
| Status text (R, B) | Bottom bar, above the buttons. It carries errors, so it must be able to wrap |
| Start, Ask both, Ask A, Ask B, follow-up box (R, B) | Bottom bar |
| Open as notes tab, Save to library, Close (R, B) | Window header, right |

### Memory

| Today | New place |
|---|---|
| Search box, Search button | Header. Enter searches; Esc or the clear button shows everything again |
| Search… (dialog that searches and opens a hit) | **More** menu, as "Search in a separate window…" |
| Add note…, Add file…, Add URL… | Header, one **Add** menu |
| Analyze memory… | Header, same text (F23) |
| Rebuild, Show hidden, Trash… | **More** menu. Trash below a separator |
| Open item | Right panel, primary button. Double-click and Enter in the list, double-click on the map |
| Hide from memory | Right panel, list menu, map menu, Delete key |
| Delete from library… | Right panel under its own **More** button, list menu, map menu. Red text, below a separator, never beside Open |
| Node list, multiple selection | Left, grouped by project, with a colour dot per project and an icon per kind |
| Neighbors text | Right panel: kind and project, title, text, concepts, closest items with shared words. The internal id disappears from view |
| Status text | Bottom line. It carries errors and load warnings, so it must be able to wrap. The folder path moves to its tooltip |
| 2D fallback map and its reason | Same place as the map, in the same colours |
| Close | Header, right. Esc closes as today, but first closes an open analysis |

### Map page

| Today | New place |
|---|---|
| 2D / 3D, Colour | Top left, as two switches: 3D or 2D, Project or Theme |
| Reset view | Top right: **Fit** |
| Strength, Similar, Derived, Linked | Top right: **Lines** menu |
| Hover text, line details | Label at the item; line details also in the right panel |
| Legend | Bottom left, with swatches and shapes |
| fps | Not visible. Keep sending the message; `LastMeasuredFps` uses it |
| Open, Hide from memory, Delete from library… | Map menu, unchanged |

### Analyze memory

| Today | New place |
|---|---|
| Method text | One sentence, with the full text under "How it works" |
| Lines per section | Folding sections: Themes, Near-duplicates, Open questions (Possible gaps), Bridges, Loose items (Orphans), Health. Source balance becomes the small bar in Themes |
| Discuss this theme | On the selected line |
| Add to session | On the selected line, only when the map was opened from Research or Blog |
| Hide selected duplicate… | **Hide this one** on each of the two items, with the same confirmation |
| Export report…, Save to library | Bottom of the panel |

### Red-team, Discuss, Summarize

T = Red-team, D = Discuss, S = Summarize.

| Today | New place |
|---|---|
| Header text and context line (T, D) | Window header |
| Library… (T, D) | Left, **Library context**, with what is attached |
| Primary, Partner (T) | Left, **Models**, with badges |
| Summarize, Fact-check models (S) | One row under the header, with badges |
| Source, Refresh, Library item…, Open as tab (D) | Left, **What you discuss**. Open as tab appears only for a library item |
| Folio skill, guidance, memory, web search, provider, queries (T, D) | Left, the same folding sections as Research |
| Quoted passage, Quote selection, Clear quote (D) | Directly above the question. It stays editable; the cross clears it |
| Transcript (T, D), Preview (S) | Centre, the largest part |
| Start opening round (T) | Bottom bar. Primary before the round, quiet afterwards. Text comes from code |
| Ask both, Ask A, Ask B, follow-up box (T) | Bottom bar |
| Agent choice and Send, Ask A, B, C, both (D) | Bottom bar. Ask C only when Model C is on |
| Insert last reply (D) | On the last reply |
| Summarize, "Summarize again" (S) | Bottom bar. Primary before the result, quiet afterwards |
| Open as notes tab, Save to library… | Header (T, D), bottom bar (S) |
| Status text, Close | Bottom bar; header |

### Library

| Today | New place |
|---|---|
| Project list, New project | Left, with number of items and "linked folder" |
| Library path | Tooltip of the window heading |
| Linked folder text | Under the project name |
| Add file…, Red-team, Continue research | Project header. Continue research is primary |
| Rename, Link folder…, Open folder | **More** menu of the project, and right-click |
| Delete project | Last in that menu, red, below a separator |
| Open item, Discuss, Remove item | On the selected row, and right-click. Double-click opens. The Delete key asks first |
| Item list with kind, linked, hidden, human | Columns: icon, title with labels, kind, date. Same order as now |
| Text about `agent.json` and focus items | Tooltip on Continue research and Red-team |
| Memory…, Guidance… | Window header |

### Guidance

| Today | New place |
|---|---|
| Tabs FOLIO.md, RULES.md, MORAL.md | Left: Instruction, Rules, Moral, with the file name |
| Tab Folio skills and its list | Left, **Skills per subject**. "seed" and "generated" stay visible |
| Four text boxes | Right, one at a time. All keep their text while you switch |
| Restore seed skill… | Header of the skill, only for shipped skills |
| Restore defaults… | Bottom bar, quiet |
| Save, status text | Bottom bar. Save saves everything, as today |
| Path and explanation | Tooltip and window header. Keep the message that a prompt cannot guarantee refusal and that human review remains the last layer |

### Settings

| Today | New place |
|---|---|
| Model A, B, C: provider, model, Refresh; switch for Model C | **Models** |
| Test both keys with its result | **Models** and **Keys**, one shared status |
| Anthropic, OpenAI, Tavily, Brave keys | **Keys**, with the source of each key as shown now. Never show a key |
| Library root, Browse…, Default | **Library folder** |
| Max input, max output, continuations, warning | **Size limits**. The warning also shows on **Models**, because the model causes it |
| Explanation about environment variables and defaults | With the fields it belongs to |
| Save, Cancel | Fixed bottom bar, visible on every section |

### Small dialogs

Every button, field, status text, default button, and Esc behaviour stays. See P9 for the shared pattern.

---

## P0: Safety net

### Goal
A lost button is caught by a test, not by the maintainer.

### Implementation notes
- Confirm branch, clean tree, and baseline tests.
- Add an internal override for the settings folder. Use it in the window tests.
- Add an inventory test: every `x:Name` and event handler that `MainWindow`, `ResearchWindow`, `BlogWindow`, `MemoryWindow`, `MemoryAnalyzeWindow`, and every other window and dialog have now still exists after the redesign. For the main window, compare the set of handlers reachable from menus and buttons.
- Add load tests for `MainWindow` (start screen; fixes F11) and for all seven Research modes.
- Add a screenshot helper outside the shipped app. It opens a window off-screen with invented content and saves a PNG in a temp folder. WebView2 content does not appear in it; use a real screen capture for the document view.
- Add load tests for the windows and dialogs that have none. Today only Research, Discuss, Continue research, Blog, Quick note, Red-team, and Memory have one.
- Capture "before" images at 100% and 150%.

### Acceptance
- **R1** All tests pass, and none of them read or write the real settings folder.
- **R2** Removing one handler from the XAML makes the inventory test fail.
- **R3** "Before" images exist for all windows in scope.

---

## P1: Theme

### Goal
One file defines how Folio looks. Nothing visible changes yet.

### Implementation notes
- Add `Theme/FolioFluent.xaml`: merge `Fluent.Light.xaml`, then add the tokens and these styles: primary, standard, and quiet button; sidebar item; card; section (Expander with count or summary); panel; badge; heading; secondary text.
- Merge it in the resources of each redesigned window, and in `MarkdownTabView`. Not in `App.xaml` (F2).
- Override the Fluent accent brushes (F5). Check rest, hover, pressed, focus, checked, and disabled.
- When Windows uses a contrast theme, load `Fluent.HC.xaml` instead and use system colours.
- Add one `SpeakerPalette` helper for role colours and badges. Use it in `AppendTurn` of Research, Blog, Discuss, and Red-team (F9). In Discuss and Red-team this changes colours only.
- Leave the existing keys in `App.xaml` alone, except the accent: `#0F766E` and `#0B5F59` (F8).

### Acceptance
- **R1** A test loads the theme without an `Application` object.
- **R2** Windows that are not redesigned yet are identical to the "before" images, apart from accent and role colours.
- **R3** A test checks a contrast of at least 4.5 for every text and background pair in the token table.
- **R4** Model A has the same colour in all four windows.

---

## P2: Main window

### Goal
From a wall of 17 buttons to a calm workspace.

### Implementation notes
- Sidebar 216 wide, 48 with icons only. The menu button switches it. Below a window width of 1000 it starts narrow. Do not store this.
- **Sidebar items are commands, not pages.** They open a window, so they never look "selected".
- Narrow sidebar: tooltips and accessible names on every icon.
- The start screen has six cards, all with existing handlers: New, Open, Import from URL, Quick note, Continue previous research, Blog post. New is the primary one.
- Tabs: rounded top, semibold when active, close button with a hover state. `BuildHeader` creates them in code; long names get an ellipsis and keep their tooltip.
- With many tabs, the active tab and the Save button stay reachable.
- Never let the sidebar cover the preview (F12).

### Acceptance
- **R1** The inventory test passes. Every command was opened once by mouse and once by keyboard.
- **R2** All shortcuts work: Ctrl+N, O, S, W, and Ctrl+Shift+N, E, R, T.
- **R3** Open, edit, save, close with unsaved changes, and opening a second file from Explorer work as before.
- **R4** At 800 × 520 and at 150% scaling nothing is clipped or unreachable.
- **R5** The maintainer has seen the screenshots and approved the direction.

---

## P3: Research

### Goal
Setup on the left, conversation in the centre, results on the right.

### Implementation notes
- Left panel 288 wide, own scrolling, can be hidden with the button in the header. Sources and Models start open; the rest is folded, with its current value in the section header.
- Build the left panel so Blog can reuse it. If a shared control would force logic to move out of code-behind, share styles only and keep two XAML files.
- **Before the round:** the centre shows the paste area and, per mode, the constraint brief and attached notes. The bottom bar shows the status and **Start** as the only primary button. The follow-up box is hidden.
- **After the round:** transcript and follow-up box appear. **Ask both** becomes primary, and Start becomes a quiet button that keeps its text from code ("Restart…" or "Expand…").
- **During a round:** a thin progress bar and a **Stop** button (F7). Stop cancels and keeps the window open. Do not give Stop `IsCancel`. Close and Esc during a round ask for confirmation first. Keep an ordinary cursor; the progress bar replaces the wait cursor.
- The empty result panes say what will appear there, instead of showing two blank boxes.
- The A and B badges show the **role**. If slot C fills role A, the badge stays A and the label names the slot, as it does now.
- Below a width of 1180, hide the left panel after the first round. The user can always bring it back.
- Check that Fluent does not add borders, hover colour, or height to the text boxes that `AppendTurn` creates.

### Acceptance
- **R1** All seven modes load, with the right optional fields.
- **R2** Without keys, Start is disabled and the reason is visible without scrolling.
- **R3** Continue restores sources, notes, and results. This can be tested without a model call, through `PrefillContinue`.
- **R4** Stop keeps the window and the text typed so far. A test covers Stop, Close, and Esc during a round.
- **R5** At 980 × 640 and at 150% everything is reachable. Both splitters work.
- **R6** Source list, further reading, and every Add command work by keyboard alone.
- **R7** Opening the window takes no noticeably longer than before. Measure both.

---

## P4: Blog

### Goal
Start with the idea, not with the settings.

### Implementation notes
- Reuse the P3 panel, bottom bar, progress, and Stop behaviour.
- **Before the draft:** brief and examples are large and in the centre. Language and voice, and Paste extra text, are folded, with their current value in the header.
- **After the draft:** the transcript is a readable column of at most 760 wide. Text stays selectable.
- "Unpublished" stays visible in the header in every state.
- A brief from a saved note is visible immediately, without unfolding anything.
- If the paste area contains text, its header says so while folded, because Start adds that text as a source.

### Acceptance
- **R1** Opening from the menu, from a quick note, and without a document all work.
- **R2** Reset voice, changing language, and Saved note behave as before.
- **R3** Stop, Close, and Esc behave as in Research.
- **R4** At 840 × 640 and at 150% everything is reachable.

---

## P5: Memory map

### Goal
A light, readable map that shows at once what belongs together. Only the four page files change: `index.html`, `map.css`, `map.js`, `boot.js`.

### Implementation notes
- Fix F14 and F15 first, each with a check that fails on the old code.
- **Contract:** keep every message type and field in `MemoryMapPayload`, the element ids, the virtual host, and the strict Content-Security-Policy. No inline styles or scripts in the HTML, no `innerHTML`, no network. Setting `element.style` from the script is allowed.
- **Colour:** sort groups by size, then by name. The six largest get a palette colour, the rest are grey. The WPF list uses the same assignment, so send it from one place or test that both agree.
- **Shape:** sphere for sources, box for notes, octahedron for everything made in Folio (Research, Red-team, Summarize, Discuss, Blog). Colour is never the only signal.
- **Glow:** one soft sprite per item, very transparent, in the group colour. This gives the clouds in the mockup. Share one texture, and leave it out above 500 items.
- **Labels:** HTML elements over the canvas, filled with `textContent`, at most 14, never overlapping. Order: selected item, its neighbours, item under the mouse, theme names.
- **Lines:** grey, stronger similarity is more opaque. WebGL ignores line width on Windows, so do not rely on it. Derived is dashed purple, Linked is solid ink. Draw an unknown type as a plain line instead of hiding it, so G9 can add one.
- **Selection:** the item gets a ring; its neighbours and lines stay clear; the rest fades to 20% but keeps its size. A selected line is highlighted together with both ends (F17).
- `pick` chooses the nearest hit over all shapes, not the first shape with a hit.
- Panning follows the screen, also after turning.
- **Fit** uses the space that toolbar and legend leave free. Selecting does not move the camera.
- The strength slider starts at the same value as now.
- Draw only when something changes, as today. Skip the camera move when Windows asks for less motion.
- Support a Windows contrast theme with `forced-colors`.

### Acceptance
- **R1** In 2D the invented library fills the map in both directions.
- **R2** Twelve drags across the map select nothing. A click selects, and a small tremble of the hand still counts as a click.
- **R3** All four test projects can be told apart, also in a greyscale screenshot through legend, labels, or shape.
- **R4** Selecting an item, a line, and a group each look different.
- **R5** Speed with a large synthetic library is measured before and after, and is not noticeably worse. See `MEMORY-BENCHMARKS.md`.
- **R6** All existing G5 tests pass unchanged.

---

## P6: Memory window and Analyze

### Goal
The map is the largest thing on screen, and the analysis works on the map instead of covering it.

### Implementation notes
- Three columns: list 248, map, right panel 312. The menu button hides the list. The right panel appears only when something is selected.
- Below a width of 1100 the list starts hidden. Nothing may slide over the map (F12).
- **Right panel states:** one item; several items (count, Hide, Delete); one line (both titles, type, strength, shared words). Clicking a closest item selects it, through the existing selection code.
- Shared words come from the line between two items. If there is no line, show only title and strength.
- Write "Closest items" and "shared words", not "nodes", "term-space", or "TF-IDF". Keep saying that closeness is not proof.
- **Analysis panel:** 428 wide, in place of the right panel; it hides the list while open. Move the code of `MemoryAnalyzeWindow` into a control and keep its logic. While open, the map is coloured by theme; closing restores the user's choice.
- Build the rows from `NodeIds` and the index, not by cutting up the sentences. The sentence itself stays visible on the selected row. `ToMarkdown` and the exported report do not change.
- Sort themes by size, and bridges by number of projects. Show five bridges, then "Show all" (F21).
- Run the analysis in the background, with a progress bar. Ignore the result if the window was closed.
- After hiding a duplicate, both the analysis and the map refresh.
- **Clear highlight:** a "Showing 10 of 24" button above the map (F18). It belongs in the page, because of F12, and needs one new message. Add it to `MemoryMapPayload` with a test. This is the only allowed change in `Library/`.
- **Empty memory:** a short explanation with the three Add buttons in place of the map.
- Update the G7 test of F23 so it checks the new control for "Discuss this theme", "Add to session", and "Hide this one".

### Acceptance
- **R1** The inventory test passes for all three Memory tables above.
- **R2** The map covers at least 40% of the window with the right panel open, and at least 60% without list and panel, at 1280 × 800.
- **R3** Selecting a theme lights up exactly its items while the panel stays open.
- **R4** Hide, Show hidden, Delete, Trash, and Restore work on a temporary library. Delete still asks first, and Hide never deletes.
- **R5** Opened from Research and from Blog, Add to session delivers the items. Opened from the main window or Library, the button is absent.
- **R6** Everything on the map can also be reached through the list by keyboard.
- **R7** Without WebView2, the fallback map and its reason appear and selection works.
- **R8** At 860 × 520 and at 150% everything is reachable.

---

## P7: Red-team, Discuss, Summarize

### Goal
The conversation looks and works the same everywhere.

### Implementation notes
- Reuse the left panel, bottom bar, progress, Stop, and close behaviour from P3 (F7). Do not make a third variant.
- Red-team and Discuss have no result panes. Their answers stay in the conversation, in the role colours, in a column of at most 860 wide. Text stays selectable.
- Red-team locks its settings after the opening round. Show that with one line in the left panel, "Fixed for this session", instead of only grey controls.
- Discuss: keep the current keys in the question box and Send as default button. All Ask buttons stay visible; below a width of 1000 they move into one **Ask…** menu beside Send.
- Discuss opens without starting anything, and without a document it can still open a library item.
- Summarize stays a small window. After the result, **Open as notes tab** is primary.
- Discuss can also be opened from Analyze memory with a theme. Test that route.

### Acceptance
- **R1** The inventory test passes for all three windows.
- **R2** Stop, Close, and Esc behave as in Research, also when Discuss is opened as a separate window.
- **R3** With Model C on and off, the right buttons appear in Discuss.
- **R4** Quote, clear quote, refresh, switching source, and inserting a reply behave as before.
- **R5** At the current minimum sizes and at 150% everything is reachable.

---

## P8: Library, Guidance, Settings

### Goal
Find your work, know what steers the models, and change a setting without searching.

### Implementation notes

**Library**
- Group commands by what they act on: library, project, or item (F27). Below a width of 900 the date column disappears first.
- An empty library and an empty project each explain the next step with one button.
- Delete project: the confirmation says that the project and its items are **permanently** deleted, names the project and the number of items, and has No as default. Do not change `LibraryStore` (F24).

**Guidance**
- Keep the four text boxes and their names. The left list only decides which one is visible.
- Show "edited" at each changed text. Close and Esc ask: save, discard, or stay (F25).
- Keep saving a skill when another one is chosen, but say so in the status line.

**Settings**
- Default size 960 × 700, resizable, minimum 720 × 520 (F26).
- All fields stay in one window and are only shown or hidden, so typed values survive switching sections and `BuildDraftSettings` keeps working.
- The A, B, and C badges use the shared palette.
- If `ORCHESTRATOR-MODEL-PROVIDERS.md` has run, there are more providers and fields. Redo this inventory first.

### Acceptance
- **R1** The inventory test passes for all three windows.
- **R2** Every Library command works on a temporary library. Cancel in any question changes nothing.
- **R3** Unsaved text in Guidance cannot disappear without a question.
- **R4** Saving Settings without changes gives the same file as saving from the old window. Tested with the override from P0, never with the real file.
- **R5** Empty key fields keep the stored keys. No key appears in a screenshot, tooltip, or log.
- **R6** Settings fits on a screen of 1536 × 864, with Save visible.

---

## P9: Small dialogs

### Goal
One pattern for seventeen dialogs, applied in one pass.

### The pattern
- White surface, a heading of 20 semibold that says what you do here, at most one line of explanation, margin 24.
- Labels above fields. Fields as wide as the dialog. No fixed heights on controls (F2).
- Grey bottom bar. Left: status or a rare action. Right: primary button first, then Cancel or Close.
- One primary button. Enter and Esc do the same as today.
- Lists use the row style of Library: title first, details muted, never a raw address as the only text.
- Errors appear in the dialog where a status text exists today.
- A dialog that grows with its text uses `SizeToContent="Height"` with a maximum.

| Dialog | Extra attention |
|---|---|
| Convert, Save to library, Save document, Import from URL | Pure pattern. Keep the MiKTeX link in Convert |
| Import progress | Cancel and the X both stop the work first. Keep that |
| Combine | List with the buttons beside it; AI choice folded until checked |
| Quick note | Two columns: saved notes, editor. Delete is quiet and separate. Keep the question about unsaved text |
| Pick a note, Pick a library item, Continue research, Attach library, Memory list | Same list style. In Memory list, **Empty trash…** is red and on the left, never beside Restore |
| Search memory, Search links | Search on top, results in the middle, actions below. In Search memory, adding a note is folded, except when it was opened with **Add note…** |
| Add text, Folio skill | The large text field gets all the space |
| Edit selection with AI | The largest. Instruction and actions on top, web search folded, original and draft side by side. Accept is primary only when there is a draft. It already has Stop; use the shared style |

`SaveToLibraryDialog.PromptText` asks for a name in a small dialog. It follows the same pattern.

### Acceptance
- **R1** The inventory and load tests pass for every dialog.
- **R2** For each dialog, Enter, Esc, and Tab order match the "before" behaviour or are better, listed in a table.
- **R3** No clipped text at 100% and 150%, also with a long Dutch title.
- **R4** No window in the app still uses the old look.

---

## P10: Check and hand over

- Update `README.md` where it mentions the toolbar, and add the new layout and Stop to `docs/SMOKE-MULTI-SOURCE.md`.
- Search the interface texts for places that no longer exist, such as "toolbar". Menu paths such as "Edit → Settings…" stay correct.
- Run the smoke checklist for every window, and open each dialog once.
- Put "before" and "after" side by side for the maintainer.
- Remove styles from `App.xaml` that nothing uses any more. Search first; keep the accent keys if in doubt.
- List what was left for later: dark mode, project trash (F24), bridges and themes (F21, F22).

### Acceptance
- **R1** All tests pass, including the new ones.
- **R2** Each finding F1 to F27 is marked as fixed, avoided, or left alone on purpose.
- **R3** The maintainer has run one live Research round, one Blog draft, and one Red-team round.
- **R4** The app was checked in a Windows contrast theme, and on Windows 10 if available. If not, say so.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: Folio (src/Folio.App), WPF .NET 9, no Docker, no database
Design: docs/design/folio-fluent-mockup.html; tokens and inventory in docs/ORCHESTRATOR-UI-REDESIGN.md
Findings to respect: <F numbers>
Out of scope: <milestone + global exclusions>
Safety: never touch the real %AppData%\Folio; never run new App() in a tool; no model calls; no commits
Reuse: SessionWindowSupport, ModelPairUi, SpeakerPalette, Theme/FolioFluent.xaml
Acceptance: <R1..Rn>
Prior: <what the previous milestone shipped>
Do not break: x:Names, handlers, shortcuts, constructors, Prefill methods, "nothing starts by itself"
Return: files changed, tests added, screenshots, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done

P0 to P10 are accepted, and a person can:

1. Open Folio and see at once how to begin
2. Read and write with the document as the largest thing on screen
3. Start a research round or a blog draft without scrolling past settings
4. Stop a round without losing the window
5. Turn their memory around, see what belongs together, and see why
6. Recognize every window as part of the same app
7. Find every function that was there before
