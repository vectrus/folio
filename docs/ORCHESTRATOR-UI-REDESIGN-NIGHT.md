# Night run: Folio visual redesign, unattended

You are the **parent orchestrator** for `docs/ORCHESTRATOR-UI-REDESIGN.md` ("the plan"). The maintainer is asleep. Work from P0 to P10 without stopping and without asking questions.

This document changes *how* you run the plan, not *what* you build. Where the two differ, this document wins. All safety rules, "Do not break" rules, exclusions, and inventories in the plan stay in force.

Start your answers with the name of the model you are, as the user rules ask.

**Night folder** (outside the repository): `%LOCALAPPDATA%\FolioNight`, called `NIGHT` below.

---

## Step 1: Wait for the other agents

Another agent was changing this repository when this was written (`ORCHESTRATOR-MODEL-PROVIDERS.md`). Until this step is complete, **write nothing in the repository**, run no build or test in it, and do not change branches. Reading is fine.

1. Start this in the background:
   `powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\FolioNight\wait-for-agents.ps1"`
2. Wait for it with `AwaitShell`, up to 7000000 ms at a time. A wait that ends without `READY` is normal: wait again. Do not end your turn and do not start "something small" in the meantime.
3. The script is ready when the repository has been quiet for 60 minutes, or for 15 minutes after the other agent has written `NIGHT\other-agents-done.txt`.

| Result | Do |
|---|---|
| `READY` | Go to step 2 |
| `STILL-BUSY` (after 12 hours) | Change nothing. Write the report and stop |
| The script fails | Fix or replace it with the same rules. Never skip the wait |

---

## Step 2: Make a safe starting point

1. Read `NIGHT\other-agents-done.txt` if it exists, `git status`, and the recent changes. Note which milestones of the other plans are finished.
2. Build and run all tests with the command from the plan.

| State | Do |
|---|---|
| Builds, all tests pass | Continue |
| Builds, some tests fail | Do not repair the other agent's work. Record the failing tests as the baseline and continue. None may be added |
| Does not build | Wait once more with `-QuietMinutes 120`. If it still does not build, write the report and stop |
| The other plan stopped halfway | Continue. Its work is kept in the checkpoint below. Name the unfinished milestone in the report |

3. Create the branch `ui-fluent` from the current state, with the uncommitted work still in place. If that name exists, use `ui-fluent-2`.
4. Look through the list of uncommitted files for keys, `settings.json`, personal documents, or the address of the company AI. Leave any such file out and report it.
5. Commit the rest as `Checkpoint before the visual redesign`. This saves the other agents' work and gives a point to return to. The original branch stays where it was.

**Commit permission.** By starting this document the maintainer allows local commits on `ui-fluent`, replacing "the maintainer commits" in the plan. Never push, merge, rebase, amend, reset, stash, clean, or delete a branch, and never commit to another branch.

### The code may be newer than the plan

- Redo the inventory for every window that changed since the plan was written. **The current code wins:** a button or field that is not in the plan's inventory is kept and gets a logical place.
- Test isolation for settings may already exist (`SettingsIsolation.cs`). Reuse it; do not add a second override.
- If the provider plan gave Settings the sections Connections, Models, Answers, Limits, and Library and search, keep those sections and all their explanations. Put them in the left list of the new design instead of the four sections in the mockup.
- If "similar meaning" lines (G9) exist, give them their own line style and a place in the **Lines** menu.
- Do not start G9 or any other plan yourself.

---

## Step 3: Build P0 to P10

For each milestone: short plan, implement, test, screenshots, compare with the mockup, commit as `UI P<n>: <title>`.

**The three approval stops are replaced.** After P2, P4, and P6, do this instead and continue:
1. Put the new screenshots beside the mockup images and look at both.
2. List the differences. Fix what is clearly worse than the mockup: clipped or overlapping text, uneven spacing, wrong colours, more than one primary button, unreachable controls.
3. Save the images in `NIGHT\shots\P<n>` and note what is a matter of taste.

**Acceptance that needs a person** is marked "open for the maintainer", and does not stop you: approval of the look, live model rounds, Windows 10, and trying a contrast theme. Do not change Windows settings such as theme, scaling, or language. Test 150% by rendering at that scale.

**Before each commit**, check which files changed. If a file changed that you did not touch, another agent is active again: leave that file out, run the wait script again, and then rebuild and retest.

**Keep a logbook** in `NIGHT\progress.md`: after each milestone the status, commit, test count, exclusions, and open points. If your context gets shortened, read this file, the plan, and `git log` first, and continue where you were. Do not repeat finished milestones.

Milestones run one after another, never two agents editing at once. A fresh child agent per milestone is fine; check its work yourself.

### When something does not work

1. Try at most three really different solutions.
2. Then choose the simplest version that keeps every function, even if it looks plainer. Note it.
3. If a window cannot be finished safely, restore only your own changes to that window from the last commit, so it keeps its old look and works. Note it and continue.
4. P0 and P1 are the foundation. If one of those cannot be completed, stop and write the report. If P3 fails, build P4 and P7 on the theme from P1 without the shared panel.

Never pass a test by deleting, skipping, or weakening it. The only existing test that may change on purpose is the one in F23, plus tests that check text you moved according to the inventory; list each of those in the report.

**Choices:** decide yourself in this order: the inventory, the plan's text, the mockup, then the calmest option. Write important choices in the logbook. Do not use `AskQuestion`.

### Limits that hold all night

- Never read, change, or delete the real `%AppData%\Folio`, any library, or `settings.json`. Do not start the real app with the maintainer's data. Use temporary folders.
- No model calls, no paid requests, no `ollama pull`, no new packages, no installs.
- Do not close programs or stop processes that you did not start.
- Do not control the mouse, keyboard, or screen. Render windows off-screen, as the plan describes.
- Deleting a project stays as it is, apart from the honest warning (F24).

---

## Step 4: Finish

1. Run all tests once more, and a Release build.
2. Check that the last commit is on `ui-fluent` and that nothing was pushed.
3. Write `NIGHT\MORNING-REPORT.md`, short and in plain language, in this order:
   - Is the app usable: yes or no, with the test count before and after
   - What is new, per window, with finished, plainer than designed, or old look kept
   - What the maintainer should look at first (at most five points)
   - What was not tested, and what is open for a person
   - Findings F1 to F27: fixed, avoided, or left alone
   - How to try it, and how to go back to the checkpoint without losing work
4. Make `NIGHT\before-after.html` with the before, mockup, and after image of every window side by side.
5. Give the same summary in the chat, with the main images.

You are done when the report exists, not when the work gets difficult.
