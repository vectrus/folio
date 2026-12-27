# Models and keys

Open **Edit → Settings…** to choose which AI models Folio may use.

## Connections

A connection is a service that answers. You can use Anthropic, OpenAI, Gemini, Hugging Face, [Ollama on this computer](help:ollama), a company server, or another server that works like OpenAI.

- Paste your key and save. Windows stores it encrypted for your account, and Folio never shows it again.
- A key only goes to the service you entered it for.
- An empty key box leaves the saved key as it is. Use **Replace** or **Remove** to change it.

Online services receive the text you send and may charge you for it.

## Models A, B and C

Most sessions use two models: one writes, the other checks. Choose a connection and a model for A and B. Blog post works with one model; a second is optional there. Model C is optional, so you can use another pair for some work.

If the list stays empty, choose **Refresh** or type the name of the model.

## Answers

| Setting | What it does |
|---|---|
| Temperature | How much answers may vary. Lower is not more true, only more alike. |
| Effort | How long the model thinks first. Higher is slower and can cost more. |
| Context size | How much text a local model can hold. Higher needs more graphics memory. |
| Max output | The longest answer. Too low cuts the text off. |

The preview in Settings shows what Folio really sends.

## Web search

Web search works without a key. With a Tavily or Brave key the results are usually better. A free key from openalex.org gives ten times more searches for scholarly articles a day; paste it under **Settings → Library and search**. Wikiquote shows where a quote may come from. That is a lead, not proof. You can turn it off for each session.
