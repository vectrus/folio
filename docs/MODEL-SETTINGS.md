# Model connections and answer settings

How to choose where Folio sends text, which model answers, and how much answers may vary. Related: [LIMITATIONS.md](LIMITATIONS.md).

Keys are typed into **Edit → Settings…**. Folio never shows a saved key. An empty key box leaves the saved key unchanged. Use **Replace** or **Remove**.

A key goes only to the server it was entered for. `OPENAI_API_KEY` is never a fallback for another connection. Folio does not follow redirects with a key attached. Use `https`, except on this computer. An `http` address on a company network asks for confirmation once.

## Add a connection

| Connection | Address | Key |
|---|---|---|
| Anthropic | Built in | Anthropic API key, or `ANTHROPIC_API_KEY` |
| OpenAI | Built in | OpenAI API key, or `OPENAI_API_KEY` |
| Gemini | `https://generativelanguage.googleapis.com/v1beta/openai/` | Gemini API key, or `GEMINI_API_KEY` |
| Hugging Face | `https://router.huggingface.co/v1` | Fine-grained token with “Make calls to Inference Providers”, or `HF_TOKEN`. The request goes to a third-party host |
| Ollama | Same address as OCR, default `http://localhost:11434` | None. Text stays on this computer unless the model is an Ollama cloud model |
| Guidance AI (company) | Entered by you | Entered by you. Label in Folio: **Guidance AI (company)** |
| Other OpenAI-compatible | Entered by you | Optional. Name an environment variable only if you want one |

Slots A, B, and optional C each pick a connection and a model. Refresh fills the model list. If refresh fails, the typed id stays. You can type an id when a server has no model list.

Ollama lists only models that can complete text. Size and maximum context appear beside the name. Folio stores the raw model id. Cloud models are marked, not labelled local.

## Activities and temperature

Temperature is set per activity, not per slot. One model can write and check; those need different values.

| Activity | Used by | Lower temperature | Higher temperature |
|---|---|---|---|
| Check and critique | Partner in Research, Blog, and Summarize; Red-team; Red-team a selection | Steadier verdicts, closer to the text | More varied objections, more false alarms |
| Summarize and combine | Summarize, Combine AI, skill generation | Closer to the source | More rephrasing, more risk of changed meaning |
| Research | Primary in Research, Gap map, Prior art, and Contradiction hunt; Research a selection | More predictable, may miss unusual angles | Broader, needs more checking |
| Ideas | Primary in Hypothesis sheet, Cross-project transfer, and Synthesis draft | Safer, more alike | More surprising, more often wrong |
| Write | Blog draft, Rewrite a selection | Plain and consistent | Livelier, drifts further from the instruction |
| Discuss | Discuss | Short and consistent | Looser conversation |

| Choice | Value sent |
|---|---|
| Automatic (default) | OpenAI 0.2. Ollama and compatible servers 0.2. Anthropic and Gemini: nothing |
| Precise | 0.2 |
| Balanced | 0.7 |
| Creative | 1.0 |
| Custom | 0 to 2, limited to what the provider allows |

These numbers are starting points. A low temperature does not prevent invented facts; it only makes answers more alike.

Effort, context size, and output size are set per slot. Effort choices: Model default (sends nothing), Low, Medium, High. Folio shows only what the model supports.

## Effect lines

| Option | What it changes |
|---|---|
| Connection | Where your text is sent. “This computer” means it does not leave your PC. |
| Model | Who answers. Larger models usually reason better, and are slower or cost more. |
| Temperature | How much answers may vary. It does not make them more or less true. |
| Effort | How long the model thinks first. Higher is slower and uses more output tokens. |
| Context size | How much text a local model can hold. Higher needs more graphics memory and can be slower. |
| Max input characters | The longest text Folio sends at once. Summarize splits longer documents. |
| Max output tokens | The longest answer per call. Too low cuts text off; thinking counts too. |
| Continuations | How often Folio asks for the rest when an answer is cut off. Each one is an extra call. |

Under each slot, **Used for** lists the features that use it now, from the saved pairs.

Under **Answers**, the preview shows connection, server, model, temperature or why it is left out, effort, input limit, and output limit. The preview uses the same rules as the request.

## Provider rules

Checked 27 December 2026. Recheck before relying on a new model family.

| Provider | Temperature | Thinking effort |
|---|---|---|
| Anthropic | Claude 4.7 and later, including `claude-sonnet-5-5`: not sent | `output_config.effort` |
| OpenAI | `gpt-5`, `gpt-5-mini`, `gpt-5-nano`: not sent. `gpt-5.1` and `gpt-5.2`: only while effort is off. `gpt-4o`: 0.2 on Automatic | `reasoning_effort` |
| Gemini | Google advises keeping 1.0 on Gemini 3; Folio warns below 1.0 | `reasoning_effort` |
| Hugging Face | Depends on the model and the host | Depends |
| Ollama | Accepted | `think` |
| Guidance AI (company) | Unknown until tested on that server | Unknown until tested |

If an unknown model rejects temperature or effort, Folio removes that parameter, retries once, remembers it for the session, and tells you.

Notes headers record what was really sent, for example `temperature not supported`.

## Local input budget

For Ollama, Folio sends `truncate: false` and `num_ctx`. The input limit is the smaller of **Max input characters** and what fits in the context after reserving output (at most a quarter of the context). The estimate is 3 characters per token. If the text does not fit, Folio refuses or, for Summarize, splits the document. It does not answer from a silently shortened prompt.

## Upgrade

Before the first write in the new format, Folio copies `settings.json` to `settings.pre-providers.json`. Old provider fields stay `Anthropic` or `OpenAi` so an older Folio can still read the Anthropic and OpenAI keys. If `settings.json` cannot be read, Folio tries `settings.json.bak`, then keeps the unreadable file under a dated name and does not save defaults over it.
