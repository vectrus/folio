# About Folio

Version {version}

Folio is a Windows workspace for reading, writing and questioning Markdown documents.

## Where your things are

| What | Folder |
|---|---|
| Settings and library | `%AppData%\Folio` |
| Language data for OCR, temporary pictures from imports | `%LocalAppData%\Folio` |

Removing Folio with the Windows uninstaller also removes `%LocalAppData%\Folio`. Your settings and library in `%AppData%\Folio` stay.

## What leaves your computer

- Text you send to an online model goes to that service.
- With web search on, your search words go to the search service.
- With a local [Ollama](help:ollama) model, the text stays here.
- The Setup check only looks at this computer. It asks your Ollama address which models it has.

## Programs by others

Tesseract, Ghostscript, OCRmyPDF, Python, Marker, Ollama, Pandoc and MiKTeX are made by others and have their own licences. Folio does not include them.
