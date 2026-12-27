# Local AI with Ollama

[Ollama](https://ollama.com) is a free program that runs AI models on your own computer. You need no account and no key, and your text stays on this computer.

There is one exception: models that Ollama marks as **cloud** run on Ollama's servers. Folio labels them as cloud models.

## Set it up

1. Open the [Setup check](help:setup) and choose **Install…** at Ollama, or [download it](https://ollama.com/download/windows).
2. Start Ollama from the Start menu. It keeps running near the clock.
3. Download a model. Open PowerShell and type:

   ```
   ollama pull qwen3:8b
   ```

4. In Folio, open **Edit → Settings… → Models**. Choose the Ollama connection for Model A or B, choose **Refresh**, and pick the model.

Some sessions use two models that check each other. You can use one local and one online model, or two local ones.

## Which model fits

A model is fast when it fits in the memory of your graphics card. As a rule of thumb, take the size of the model and add one or two gigabytes. A model that does not fit still works, but part of it runs on the processor, which is much slower.

| Graphics memory | Model size to look for |
|---|---|
| None, or 4 GB | up to about 3 GB |
| 8 GB | up to about 6 GB |
| 12 to 16 GB | up to about 12 GB |
| 24 GB | up to about 20 GB |

The [Setup check](help:setup) shows your graphics card and the models you have. The [Ollama library](https://ollama.com/library) lists all models with their size.

Models with **embed** in the name cannot write text; Folio does not offer them.

## Read scans with a vision model

A vision model can look at pictures. Folio can use one to read [scanned PDFs](help:ocr), including the figures:

```
ollama pull qwen2.5vl:7b
```

This also needs Ghostscript. Expect tens of seconds per page. The model can invent words or quietly correct them, so check the result.

## Useful commands

| Command | What it does |
|---|---|
| `ollama list` | Shows the models you have |
| `ollama ps` | Shows what is loaded now, and whether it runs on the graphics card |
| `ollama pull name` | Downloads or updates a model |
| `ollama rm name` | Removes a model and frees the disk space |

## What to expect

Local models read less text at once and make more mistakes than large online models, above all when they check facts. If a document does not fit, Folio says so or splits it. It does not quietly leave part of it out.

## If it does not work

- **No answer:** start Ollama from the Start menu, then choose Check again in the Setup check.
- **Another address:** if Ollama runs elsewhere or on another port, change the address under **Edit → Settings… → Connections**. The normal address is `http://localhost:11434`.
- **Very slow:** type `ollama ps`. If it says CPU, the model does not fit on your graphics card. Choose a smaller one, or lower the context size in Settings.
