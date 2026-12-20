# OCR setup (scanned PDFs) — Windows

Folio does not bundle OCR. If **OCRmyPDF** is installed, Folio uses it automatically when you import a PDF that has no text layer. Without it, scanned PDFs are refused with a clear message. OCR only runs when you import a file; Folio never OCRs in the background.

Quality depends mostly on step 4. Do not skip it.

1. **Python 3.11 or newer** from python.org. Tick "Add python.exe to PATH".
2. **Tesseract** with the UB Mannheim Windows installer. In the language list tick **Dutch** and **English** (plus any other language you need). Add `C:\Program Files\Tesseract-OCR` to PATH if the installer did not.
3. **Ghostscript** (64-bit) from ghostscript.com. Make sure `gswin64c` is on PATH.
4. **Best-quality language data.** Download `nld.traineddata` and `eng.traineddata` from the `tesseract-ocr/tessdata_best` repository on GitHub and copy them into `C:\Program Files\Tesseract-OCR\tessdata`, replacing the defaults. (Run the copy as administrator, or set `OcrTessdataPath`, see below.)
5. In a new terminal: `pip install ocrmypdf`
6. Check it works: `ocrmypdf --version` and `tesseract --list-langs` (should list `nld` and `eng`).
7. Start Folio and import a scanned PDF (File → Import → Import document). It can take a minute or more per ten pages; Folio stays usable while it runs.
8. The imported text starts with an HTML comment saying it came from OCR. Check names, numbers, and tables against the original.

## What Folio runs

```
ocrmypdf -l nld+eng --skip-text --deskew --rotate-pages --oversample 300 --output-type pdf in.pdf out.pdf
```

Pages that already have text are left alone (`--skip-text`). The result goes to a temporary folder and is deleted after import. Your original PDF is never modified.

## Optional settings

Add these to `%AppData%\Folio\settings.json` (keys are case-insensitive):

| Key | Meaning | Default |
|---|---|---|
| `OcrLanguages` | Tesseract codes joined with `+` | `nld+eng` |
| `OcrmypdfPath` | Full path to `ocrmypdf.exe` if it is not found automatically | empty (PATH and Python `Scripts` folders) |
| `OcrTessdataPath` | Folder with `tessdata_best` files; sets `TESSDATA_PREFIX` for OCR runs only | empty |

The environment variable `FOLIO_OCRMYPDF` can also point at `ocrmypdf.exe`.

## Troubleshooting

| Message | Likely cause |
|---|---|
| "OCR is not available (OCRmyPDF is not installed…)" | Step 5 not done, or `ocrmypdf` is not on PATH. Set `OcrmypdfPath`. |
| "Tesseract may be missing" | Step 2, or Tesseract is not on PATH. |
| "Ghostscript may be missing" | Step 3. |
| "A Tesseract language file … is missing" | A code in `OcrLanguages` is not installed. Check `tesseract --list-langs`. |
| "OCR ran but found almost no text" | Very faint scan, or the wrong language. Try a better scan or set `OcrLanguages`. |

## When Tesseract is not good enough

For difficult layouts (multi-column pages, tables, handwriting), use a stronger engine outside Folio (a cloud document-AI service, a vision model, or a local tool such as Surya or Marker), then import the resulting text-layer PDF or Markdown.
