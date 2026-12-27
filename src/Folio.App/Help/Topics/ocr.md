# Scanned PDFs (OCR)

A scan is a picture of a page. OCR (optical character recognition) reads the letters in that picture. Folio only uses it when a PDF has no text of its own, and only when you import it. Your original file is never changed.

## What you need

Folio does not include these programs. They are free.

| Program | What it does |
|---|---|
| Tesseract | Recognises the letters |
| Ghostscript | Turns PDF pages into images |
| Python | Needed to install and run OCRmyPDF |
| OCRmyPDF | Drives the other programs |
| Language data | The languages Tesseract can read |

## Install them

1. Open the [Setup check](help:setup). It shows what is already there.
2. Choose **Install…** at each missing program, from top to bottom. Folio shows the command first and runs it in a PowerShell window.
3. Choose **Check again** after each one. You do not have to restart Folio.
4. At **Tesseract language data**, choose **Download…** for the most accurate files.
5. Import a scanned PDF. Count on a minute or more for ten pages.

If the Tesseract installer seems to hang, a language question is probably waiting behind another window. Use Alt+Tab to find it.

You can also download the programs yourself:

- [Tesseract for Windows](https://github.com/UB-Mannheim/tesseract/wiki)
- [Ghostscript](https://ghostscript.com/releases/gsdnld.html), the 64-bit version
- [Python](https://www.python.org/downloads/windows/)
- [OCRmyPDF](https://ocrmypdf.readthedocs.io/en/latest/installation.html)

## Three ways to read a scan

| Method | Good at | Keep in mind |
|---|---|---|
| OCRmyPDF with Tesseract | Books and letters, long documents | Text only; tables lose their shape |
| A vision model in [Ollama](help:ollama) | Short documents with layout, tables or pictures | Slow; can invent or correct words |
| Marker | Columns and tables | Large download; slow without a graphics card; licence limits commercial use |

Folio chooses by itself. For up to 30 pages it uses the Ollama vision model when you have one, and otherwise Marker or OCRmyPDF.

## Better results

- Scan straight, at 300 dpi or more.
- Set the right languages. The default is Dutch and English.
- Always check names, numbers and tables against the original. Text from OCR starts with a note that says so.

## Change the settings

These are in `%AppData%\Folio\settings.json`. Close Folio before you edit the file, and keep a copy.

| Name | Meaning |
|---|---|
| `OcrLanguages` | Language codes joined with a plus, for example `nld+eng+deu` |
| `OcrEngine` | `auto`, `ocrmypdf`, `marker` or `ollama` |
| `OcrTessdataPath` | Folder with the language files |
| `OllamaVisionModel` | The vision model, default `qwen2.5vl:7b` |
