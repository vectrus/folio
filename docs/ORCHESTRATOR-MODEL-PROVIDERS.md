# Orchestrator prompt: Folio model providers and answer settings

**How to use:** Paste this entire document (or from "Parent agent instructions" downward) into a new Cursor Agent chat with the Folio workspace open. The parent agent owns sequencing. It must not skip phases or silently implement excluded items.

**Repo:** local clone of this repository (`mdreader` / Folio)
**App:** WPF .NET 9, `src/Folio.App`. This repo has no Docker or compose file and no database; do not add them.
**Test:** `dotnet test src/Folio.Tests/Folio.Tests.csproj -c Release --artifacts-path "$env:TEMP\folio-test"`. The separate output folder avoids file locks when Folio or a shell has the normal `bin` folder open.
**Baseline when this plan was written (26 December 2026):** 274 tests passed, 0 failed.

## Goal

1. **Choose.** Each model slot (A, B, C) can use Anthropic, OpenAI, Gemini, Hugging Face, local Ollama, the company AI of Guidance, or any other OpenAI-compatible server.
2. **Steer.** Temperature per activity, and thinking effort, context size, and output size per slot.
3. **Understand.** Every setting says what it changes in Folio, where it is used, and whether the chosen model accepts it.
4. **Keep.** Existing settings, keys, and behaviour survive the upgrade.

---

## What is wrong today

Verified in code, in provider documentation, or by a test on the maintainer's machine.

| # | Finding | Where | Effect |
|---|---|---|---|
| F1 | A provider is an enum with two values, and every "else" means Anthropic | `AiProvider`, `AppSettings.GetApiKey`, `AiCoherenceService.CreateClient`, `AiModelLimits` | No third provider can be added safely |
| F2 | The OpenAI address is hard-coded | `OpenAiClient` | Compatible servers cannot be used |
| F3 | The model list keeps only `gpt-`, `o1`, `o3`, `o4`, and `chatgpt-` ids | `OpenAiClient.ListModelsAsync` | Models from any other server would be hidden |
| F4 | A slot is usable only when it has an API key | `AppSettings.CanUseSlot`, several windows | Ollama needs no key, so it would stay disabled |
| F5 | Temperature is fixed at 0.2 for OpenAI, except `o1`/`o3`/`o4`, and is never sent to Anthropic | `OpenAiClient.CompleteOnceAsync` | No control. OpenAI documents that `gpt-5`, `gpt-5-mini`, and `gpt-5-nano` reject the parameter, so those models should fail today |
| F6 | **Many current models refuse temperature** | Provider rules, see below | A simple temperature box would cause errors on the default model, `claude-sonnet-5-5` |
| F7 | **Ollama silently drops text that does not fit** | Measured, see below | A confident answer about a document the model did not fully read |
| F8 | Limits are derived from the model name | `AiModelLimits`, `OpenAiClient` | The maintainer has a *local* Ollama model called `gpt-4o-mini`. Names do not identify a provider |
| F9 | If `settings.json` cannot be read, Folio loads defaults; the next save overwrites the file | `AppSettings.Load`, `Save` | All saved keys are lost. An older Folio reading an unknown enum value would trigger exactly this |
| F10 | The Settings draft copies some fields and forgets others, including `OllamaUrl` | `SettingsWindow.BuildDraftSettings` | Test and Refresh would use the wrong address |
| F11 | Services create clients from `(provider, modelId)` | `AiClientFactory` in six services; `RedTeamService` has no factory | Two custom servers cannot be told apart, and the client does not know which activity it serves |
| F12 | If a model spends its whole output on thinking, the text is empty and Folio asks it to "continue" | `CompleteAsync` in both clients | Up to 20 extra paid calls without a result |

### Measured: Ollama 0.40.25, `qwen2.5:7b-instruct`, 8 GB GPU

A code was placed at the start of a 199,604-character prompt, just under Folio's default limit of 200,000.

| Request | Tokens read | Result |
|---|---|---|
| `/api/chat`, default | 16,386 of 39,958 | HTTP 200, answer **UNKNOWN** (wrong) |
| `/v1/chat/completions`, default | 16,386 of 39,958 | HTTP 200, answer **UNKNOWN** (wrong) |
| `/api/chat` with `truncate: false` | none | HTTP 400: "exceeds the available context size (32768 tokens)" |
| `/api/chat`, 60,104 characters, `num_ctx` 16384 | all 12,058 | Correct |

At `num_ctx` 16384 the model ran fully on the GPU (5.5 GB). At 32768 it needed 6.8 GB and moved 9% to the CPU. Changing `num_ctx` reloads the model.

### Provider rules (checked 26 December 2026; check again before coding)

| Provider | Temperature | Thinking effort | Source |
|---|---|---|---|
| Anthropic | Claude 4.7 and later, including `claude-sonnet-5-5`: do not send it. Any model on API version `2026-10-21`: rejected | `output_config.effort` | [Sampling errors](https://docs.braintrust.dev/kb/claude-sonnet-5-5-sampling-parameter-errors), [migration](https://openrouter.ai/docs/cookbook/evaluate-and-optimize/model-migrations/claude-5-5). Both are third-party pages: confirm in Anthropic's own documentation |
| OpenAI | GPT-5.1 and 5.2: only with effort `none`, which is the default for 5.2. Older GPT-5 models: rejected | `reasoning_effort` | [GPT-5.2 guide](https://developers.openai.com/api/docs/guides/latest-model/gpt-5.2.md) |
| Gemini | Google advises keeping 1.0 on Gemini 3; lower values may cause loops. Check Gemini 4 | `reasoning_effort`; accepted values differ per model | [OpenAI compatibility](https://ai.google.dev/gemini-api/docs/openai) |
| Hugging Face | Depends on the model and the host behind it | Depends | [Inference Providers](https://huggingface.co/docs/inference-providers/index) |
| Ollama | Accepted | Per model; `/api/show` reports it | [Compatibility](https://docs.ollama.com/api/openai-compatibility), [context length](https://docs.ollama.com/context-length) |
| Guidance | Unknown until tested | Unknown | Maintainer |

---

## Parent agent instructions

You are the **parent orchestrator**. Implement **in order P0 → P6**. For each milestone:

1. **Plan** (short) → **Implement** → **Verify** (tests plus the milestone acceptance).
2. Advance only when every **Acceptance (R*)** is met.
3. Write a 5-line status: what shipped, what was excluded, what was tested, open risks, next milestone.

### Needed from the maintainer (ask at the start; only the live test in P2 waits for it)

- Guidance AI: base URL, how the key is sent (`Authorization: Bearer` or another header), at least one model id, and any required query parameter such as an API version
- Which documents may be sent to Guidance AI, Gemini, and Hugging Face
- Keys are typed into Settings by the maintainer. Never ask for a key in chat

### Safety rules

- Before the first write in the new format, copy `settings.json` to `settings.pre-providers.json` in the same folder. If that fails, do not migrate. Never overwrite an existing copy.
- Tests never read or write the real `%AppData%\Folio`. `AppSettings` has a fixed path today, and window tests load it; add an internal override first.
- Automated tests use fake HTTP handlers. Live calls to paid services happen only when the maintainer starts them.
- Never log, print, or commit keys, prompts, or document text. Do not commit the Guidance address; the repository may be public.
- **A key goes only to the server it was entered for.** `OPENAI_API_KEY` is never a fallback for another connection. Do not follow redirects with a key attached.
- Require `https`, except for this computer (loopback). For `http` on a company network, show a warning and ask for confirmation once.
- Never delete a database, a library, or Ollama models. Never pull a model without a click.
- Do not commit or push unless asked. `docs/ORCHESTRATOR-GEOMETRIC-MEMORY.md` was untracked when this was written; leave it alone. Do not run that plan at the same time on the same branch: both change the Research and Blog windows.

### Do not break

- Check for existing methods before adding new ones. Reuse `SecretStore`, `ModelPairUi`, `TextChunker`, `PromptContextPacker`, and the retry logic in the clients.
- Keep the public constructors of the services, `OpenAiClient`, and `AnthropicClient` working, including the `(provider, modelId)` factory that tests use. Add overloads or optional parameters.
- `ModelSlot`, `ModelPair`, and the remembered pairs keep their meaning. There are still three slots.
- `OllamaUrl` and `OllamaVisionModel` keep working for OCR. OCR keeps temperature 0.
- With an untouched settings file, requests to Anthropic and OpenAI stay the same, except for fixing F5 and F12.
- Models wait for a human start. `MORAL.md` stays on.

### Work split (if using subagents)

| Work | Prefer |
|---|---|
| Connection model and request rules | `architect` |
| Implementation | `coder` |
| Fake servers, upgrade and failure tests | `tester` |
| Go/no-go | parent |

Work sequentially. Most milestones touch `AppSettings` and `AiCoherenceService`.

### Excluded

- More than three slots, automatic model choice, or silently switching to another provider after a failure
- Streaming answers, tool calling, image input, and price calculation
- `top_p`, `top_k`, penalties, and seeds. They overlap with temperature, and several current models reject them
- Starting, installing, or configuring Ollama
- Signing in through a browser (OAuth or company SSO). If Guidance AI needs it, stop and ask

---

## Target design

```
Connection   where and how: name, kind, address, key
   ↓ used by
Slot A/B/C   which model: connection + model id + effort, context, output size
   ↓ used for
Activity     what for: temperature choice
   ↓
Request rules   what this model accepts → send, leave out, or stop with a reason
   ↓
Client       Anthropic | OpenAI-compatible | Ollama
```

### Decisions already made

| Decision | Choice | Why |
|---|---|---|
| Clients | Keep `AnthropicClient`, generalise `OpenAiClient`, add `OllamaClient` | Gemini, Hugging Face, and Guidance share one protocol |
| Ollama protocol | Native `/api/chat` | Its OpenAI-compatible route cannot set the context size, and dropped text silently in the test |
| Identity | Every connection has a fixed id. Built-in: `anthropic`, `openai`, `gemini`, `huggingface`, `ollama`. Others get a generated id | Names can change, and there can be several custom servers |
| Storage | New fields in `settings.json`. The old provider fields keep only `Anthropic` or `OpenAi` | An older Folio ignores unknown fields but fails on unknown enum values (F9) |
| Temperature | Set per activity, not per slot | One model both writes and checks; those need different values |
| Effort, context, output | Set per slot | They depend on the model and the hardware |
| Label | "Guidance AI (company)" | "Guidance" already means `FOLIO.md`, `RULES.md`, and `MORAL.md` in Folio |

---

## P0: Protect the settings

### Goal
No upgrade, crash, or typing error can lose a key. Fixes F9 and F10.

### Implementation notes
- Write to a temporary file, flush, then replace. Keep the previous version as `settings.json.bak`.
- If loading fails, try the `.bak`. If that fails too, keep the unreadable file under a dated name, start with defaults, and tell the user. Never save defaults over an unreadable file.
- Build the Settings draft as a full copy of the settings, then apply the edited fields.
- Record today's requests to Anthropic and OpenAI as test snapshots, for comparison in later milestones.

### Acceptance
- **R1** A damaged file, an unknown enum value, and an interrupted write each leave the saved keys recoverable. One test per case.
- **R2** Opening and saving Settings without changes keeps every field, including the OCR fields.
- **R3** Tests do not touch the real settings folder.
- **R4** All existing tests pass.

---

## P1: Connections

### Goal
Slots point to a connection instead of an enum value. Nothing visible changes. Fixes F1, F4, F8, F11.

### Implementation notes
- Add `AiConnection`: id, name, kind, base address, protected key, key header style, optional environment variable name.
- Add a connection id per slot. If it is empty, derive it from the old provider field, so old files and existing tests keep working. Existing keys stay in their current fields.
- `Save` copies slot models into the old `AnthropicModel` and `OpenAiModel` fields. Do this only for slots that use those two built-in connections.
- Replace "has a key" with "is ready". A connection is ready when it has an address and, if its kind needs one, a key. Do not contact a server to decide this; it runs on the UI thread.
- Update messages that say "Configure an API key" to name what is missing.
- Add one shared factory, `(slot, activity) → IAiClient`, and use it in all eight AI services: the six with a factory, `RedTeamService`, and `AiCoherenceService` (Combine AI). Wrap the old factory for tests. Give `RedTeamService` an optional factory too.
- Derive limits from the connection kind first, and from the model name only within Anthropic and OpenAI.
- Environment variables: keep the existing two; add `GEMINI_API_KEY` and `HF_TOKEN`. A custom connection uses a variable only if the user names one.

### Acceptance
- **R1** An existing settings file loads with the same models, pairs, and keys, and the safety copy exists.
- **R2** Requests match the P0 snapshots.
- **R3** A slot without a key requirement can be used in every window.
- **R4** A local model named `gpt-4o-mini` does not get OpenAI limits.
- **R5** Two custom connections with the same model id reach their own server with their own key.
- **R6** The previous Folio version opens a new settings file without losing the Anthropic and OpenAI keys.

---

## P2: Gemini, Hugging Face, Guidance AI, and other compatible servers

### Goal
Four new choices through one client. Fixes F2, F3, F12.

### Implementation notes

| Connection | Base address | Key |
|---|---|---|
| Gemini | `https://generativelanguage.googleapis.com/v1beta/openai/` | Gemini API key |
| Hugging Face | `https://router.huggingface.co/v1` | Fine-grained token with "Make calls to Inference Providers" |
| Guidance AI (company) | Entered by the user | Entered by the user |
| Other OpenAI-compatible | Entered by the user | Optional |

- Give `OpenAiClient` a base address, connection name, and key header style. Join addresses safely with and without a trailing slash. If a user pastes a full `/chat/completions` address, correct it and show the result.
- Filter the model list only for OpenAI itself. If a server has no model list, let the user type an id and explain that.
- Check whether Gemini returns ids with a `models/` prefix. Store one consistent form.
- Hugging Face ids may end in `:fastest`, `:cheapest`, or a host name. Accept them unchanged. Say that the request goes to a third-party host.
- The connection test first tries the model list. If that is unavailable, it offers a very short real request, and says that this may cost a little.
- Error messages name the connection, not "OpenAI". Distinguish: address not reachable, key refused, model unknown, limit reached, and unexpected answer.
- Accept missing or `null` content. Remove a leading `<think>…</think>` block; leave the same text alone elsewhere.
- If the output limit is reached with no visible text, stop and say that the model used its output for thinking. Suggest lower effort or a larger output. Do not continue automatically.

### Acceptance
- **R1** Fake-server tests cover list, answer, continuation, rate limit, and each error type for every connection.
- **R2** A key is never sent to another host, including after a redirect.
- **R3** Empty output at the limit causes one call, not a series.
- **R4** Live, started by the maintainer: Guidance AI answers in Discuss and completes one Summarize run.
- **R5** Live, if keys are available: the same for Gemini and Hugging Face. Otherwise report them as untested.

---

## P3: Local Ollama models

### Goal
Local models work in every feature, and never answer about text they did not receive. Fixes F7.

### Implementation notes
- Add `OllamaClient` on `/api/chat`, `/api/tags`, and `/api/show`. Share the address with OCR through `OllamaUrl`.
- **Always send `truncate: false`**, and always send `num_ctx`.
- Context size per slot: default 16,384 tokens, never above the model's own maximum from `/api/show`. Keep it constant during a session, because a change reloads the model.
- List only models with the `completion` capability. This hides embedding models such as `nomic-embed-text`. Show size and maximum context beside the name.
- Keep thinking text apart from the answer.
- Ollama can also offer cloud models. Detect them, and do not label them as local.
- Use a longer time limit than the current 10 minutes; 30 minutes is a reasonable start, adjustable per connection. Cancel must stop the request.
- Clear messages for: Ollama not running, model not pulled (show the `ollama pull` command), and text too long.

**Input budget per slot**
- Add a method that returns the input limit for a slot: the smaller of **Max input characters** and what fits in the context after reserving output. For Ollama, reserve at most a quarter of the context for output.
- Estimate 3 characters per token. The English test text had 5; Dutch and code usually have fewer. If Ollama still reports that the text is too long, show its message.
- Use this limit wherever a service or window now calls `ClampMaxInputCharacters`. For a pair, use the smaller of the two. Slots with a cloud model keep today's limit.
- Summarize then splits long documents by itself. Other features explain the limit and offer Summarize or a larger context.
- Guidance and `MORAL.md` must always fit. If they do not, refuse with a reason.

### Acceptance
- **R1** The measured case (a fact at the start of a 199,604-character document) gives either a correct answer or a clear refusal. Never a normal answer based on part of the text.
- **R2** Summarize completes that document with a local model, in chunks.
- **R3** Research, Red-team, Discuss, Blog, Combine, Edit selection, and skill generation each run once on a local model.
- **R4** With Ollama stopped, every window opens without delay and the message says what to do.
- **R5** Existing OCR tests pass.
- **R6** With networking off and web search unticked, a session with only local slots works.

---

## P4: Temperature and effort

### Goal
Settings that have an effect, and honesty when they do not. Fixes F5 and F6.

### Activities

| Activity | Used by | Lower temperature | Higher temperature |
|---|---|---|---|
| **Check and critique** | Partner in Research, Blog, and Summarize; Red-team; Red-team a selection | Steadier verdicts, closer to the text | More varied objections, more false alarms |
| **Summarize and combine** | Summarize, Combine AI, skill generation | Closer to the source | More rephrasing, more risk of changed meaning |
| **Research** | Primary in Research, Gap map, Prior art, and Contradiction hunt; Research a selection | More predictable, may miss unusual angles | Broader, needs more checking |
| **Ideas** | Primary in Hypothesis sheet, Cross-project transfer, and Synthesis draft | Safer, more alike | More surprising, more often wrong |
| **Write** | Blog draft, Rewrite a selection | Plain and consistent | Livelier, drifts further from the instruction |
| **Discuss** | Discuss | Short and consistent | Looser conversation |

Follow-up questions use the activity of the role that answers.

### Choices per activity

| Choice | Value sent |
|---|---|
| **Automatic** (default) | OpenAI 0.2, as today. Ollama and compatible servers 0.2. Anthropic and Gemini: nothing |
| **Precise** | 0.2 |
| **Balanced** | 0.7 |
| **Creative** | 1.0 |
| **Custom** | 0 to 2, limited to what the provider allows |

These numbers are starting points, not measured optima. The interface must not promise that a low temperature prevents invented facts; it only makes answers more alike.

### Implementation notes
- Put the rules in one place: input is connection kind, model, effort, and activity; output is the parameters to send plus a reason for each one left out. Client, Settings, and notes use the same result.
- Effort per slot: **Model default** (sends nothing), Low, Medium, High. Show only what the model supports. Map it to `output_config.effort`, `reasoning_effort`, or Ollama's `think`.
- On OpenAI models where effort switches temperature off, effort wins. Say so.
- Unknown model: send the parameter. If the server answers 400 and names it, remove it, retry once, remember this for the session, and tell the user. Never hide it.
- For Gemini, warn when a temperature below 1.0 is chosen.
- Add the values that were used to the notes header, for example: `- Model A: … · temperature not supported · effort high`. Do not change existing header lines that tests or `ResearchDossier` read.

### Acceptance
- **R1** `claude-sonnet-5-5` never receives a temperature, whatever the user picks.
- **R2** `gpt-5` receives none. `gpt-5.2` receives one only while its effort is off. `gpt-4o` still gets 0.2 on Automatic.
- **R3** A table-driven test covers every connection kind × activity × choice.
- **R4** A rejected parameter costs one retry, and the user is told.
- **R5** With everything on Automatic, requests match the P0 snapshots, except for F5.
- **R6** Notes state what was really sent, not what was chosen.

---

## P5: Settings that explain themselves

### Goal
A person can see what each option does before using it.

### Layout
Make the window resizable and give it tabs. Keep Save and Cancel visible.

| Tab | Contains |
|---|---|
| **Connections** | List with status, Add, Edit, Remove, Test. Address, key, and where the text goes |
| **Models** | Slots A, B, and C: connection, model, Refresh, effort, output size, context size (Ollama only) |
| **Answers** | The six activities with their temperature choice |
| **Limits** | Max input characters, max output tokens, continuations |
| **Library and search** | Library root, Tavily, Brave |

### Three kinds of explanation
1. **Effect.** One short visible line under each option. Not only a tooltip.
2. **Used for.** Under each slot, the features that use it now, calculated from the saved pairs. Example: "Research (primary), Combine AI".
3. **What will be sent.** Under **Answers**, pick an activity to see: connection, server name, model, temperature or the reason it is left out, effort, input limit, and output limit. It comes from the P4 rules, so it cannot differ from the real request.

### Text to use

| Option | Effect line |
|---|---|
| Connection | Where your text is sent. "This computer" means it does not leave your PC. |
| Model | Who answers. Larger models usually reason better, and are slower or cost more. |
| Temperature | How much answers may vary. It does not make them more or less true. |
| Effort | How long the model thinks first. Higher is slower and uses more output tokens. |
| Context size | How much text a local model can hold. Higher needs more graphics memory and can be slower. |
| Max input characters | The longest text Folio sends at once. Summarize splits longer documents. |
| Max output tokens | The longest answer per call. Too low cuts text off; thinking counts too. |
| Continuations | How often Folio asks for the rest when an answer is cut off. Each one is an extra call. |

### Implementation notes
- Disable an option the model does not support, and show why beside it. Do not remove it without explanation.
- Warn when both roles of a pair use the same connection and model: the check is then not independent. Allow it.
- When a provider is changed quickly, ignore the late answer of the previous model list.
- Keep a typed model id if refreshing fails.
- Before removing a connection, name the slots that use it, and ask for another choice. Removing it also removes its key, so confirm.
- Never show a saved key. Offer **Replace** and **Remove**. An empty key box means "unchanged", as today.
- The slot lists in the other windows show connection and model, with "local" where that is true.
- Everything works by keyboard and at 150% scaling. Do not use colour alone for status.

### Acceptance
- **R1** For each activity, the preview equals the captured request in a test.
- **R2** "Used for" changes when a pair changes.
- **R3** On `claude-sonnet-5-5`, the preview says that temperature is not supported.
- **R4** Removing a connection never leaves a slot pointing to nothing.
- **R5** Window load tests cover every tab.
- **R6** Screenshots of each tab, without keys or the Guidance address, are shown to the maintainer.

---

## P6: Documentation and release check

- Update `README.md`, `docs/LIMITATIONS.md`, and `docs/SMOKE-MULTI-SOURCE.md`. Merge with edits made since this plan.
- Add `docs/MODEL-SETTINGS.md`: how to add each connection, the activity table, the effect lines, and the provider rules with the date they were checked.
- LIMITATIONS states: which providers were tested live; temperature is ignored by many current models; local models read less text and are weaker at checking; Hugging Face passes text to third-party hosts.
- `LIMITATIONS.md` says in one place that web search is on by default and in another that it is off. Check the code and correct it.
- Smoke test on a **copy** of the real settings first: upgrade, use each connection, change a temperature, stop Ollama, remove a connection, and open the copy with the previous Folio version.

### Acceptance
- **R1** All tests pass.
- **R2** Every finding F1 to F12 is marked fixed, with the test that proves it.
- **R3** The real settings are upgraded only after the smoke test on the copy.
- **R4** Providers that were not tested live are named in the final report.

---

## Prompt to paste into a child implementer (per milestone)

```
Goal: <milestone title>
Repo: Folio (src/Folio.App), WPF .NET 9, no Docker, no database
Findings to fix: <F numbers>
Out of scope: <milestone + global exclusions>
Safety: never touch the real %AppData%\Folio; fake HTTP only; no keys or company address in code, logs, or commits
Reuse: <existing classes from "Do not break">
Acceptance: <R1..Rn>
Prior: <what the previous milestone shipped>
Do not break: Research, Red-team, Discuss, Blog, Summarize, Combine, Edit selection, skills, OCR, existing signatures
Return: files changed, tests added, exclusions hit, open risks (≤25 lines)
```

---

## Definition of done

P0 to P6 are accepted, and a person can:

1. Put Guidance AI, Gemini, Hugging Face, or a local Ollama model in any slot
2. Choose how strict or free each activity is, and see what is really sent
3. Read, for every option, what it changes and where it is used
4. Trust that a local model has read the whole text, or be told that it has not
5. Upgrade without losing a key or a setting
