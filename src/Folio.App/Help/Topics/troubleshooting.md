# Troubleshooting

Start with the [Setup check](help:setup). It finds most missing programs.

## Import

| What you see | What to do |
|---|---|
| "This PDF has no usable text layer" | It is a scan. Install the programs under [Scanned PDFs](help:ocr). |
| "Ghostscript may be missing" or "Tesseract may be missing" | Install it from the Setup check and choose Check again. |
| "A Tesseract language file is missing" | Choose Download… at Tesseract language data in the Setup check. |
| OCR finds almost no text | The scan is too faint, or the language is wrong. |
| Words are stuck together or in the wrong order | The PDF has an unusual layout. Import the Word version if you have one. |
| Installing OCRmyPDF or Marker fails with an error about building a package | Your Python is too new for it. Install Python 3.12 beside it, then type `py -3.12 -m pip install --user ocrmypdf` (or `marker-pdf`). |

## AI

| What you see | What to do |
|---|---|
| A model is not ready | Open Edit → Settings… and check the connection, key and model. |
| Ollama does not answer | Start it from the Start menu. See [Local AI](help:ollama). |
| The text does not fit | Choose a model with a larger context, or work on a smaller part. |
| An answer stops halfway | Raise Max output in Settings. |

## Window and preview

| What you see | What to do |
|---|---|
| The preview stays empty | Install WebView2 from the Setup check, then restart Folio. |
| Convert / Export says Pandoc is missing | Install Pandoc from the Setup check. |

## Ask for help

Choose **Copy overview** in the Setup check and paste it in your message. It holds program versions and folders, which can include your Windows user name. It holds no keys and no text from your documents.
