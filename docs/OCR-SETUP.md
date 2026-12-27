# OCR setup (scanned PDFs) — Windows

Folio does not bundle OCR. If **OCRmyPDF** is installed, Folio uses it automatically when you import a PDF that has no text layer. Without it, scanned PDFs are refused with a clear message. OCR only runs when you import a file; Folio never OCRs in the background and never changes your original PDF.

**Easiest way:** open **Help → Setup check** in Folio. It shows what is installed, gives the command for what is missing, and runs it in a PowerShell window after you confirm. The steps below do the same by hand.

OCRmyPDF needs three other programs. Folio also finds Tesseract and Ghostscript in their usual folders when they are not on PATH, and passes those folders to OCRmyPDF. To run `ocrmypdf` yourself, all of them must be on PATH:

| Program | What it does | PATH entry it needs |
|---|---|---|
| **Python** + `ocrmypdf` | The OCR driver | the `Scripts` folder (Folio also looks there itself) |
| **Tesseract** | The OCR engine | `C:\Program Files\Tesseract-OCR` |
| **Ghostscript** | Renders PDF pages to images | `C:\Program Files\gs\gs10.xx\bin` (contains `gswin64c.exe`) |

The Ghostscript installer does **not** add itself to PATH, and winget does not carry it. That is the most common reason OCR fails on Windows ("Ghostscript was not found" / "gswin64c"). Step 5 fixes it.

## Quick path (about 10 minutes, no admin needed for most steps)

Open **PowerShell** (not as administrator) and run:

1. **Install Python 3.12 or newer** (skip if you already have it; OCRmyPDF worked on 3.14 in testing):
   ```powershell
   winget install -e --id Python.Python.3.12
   ```
2. **Install Tesseract:**
   ```powershell
   winget install -e --id UB-Mannheim.TesseractOCR
   ```
   If it says Tesseract is already installed and starts an *upgrade* that sits on "Starting package install…", an "Installer Language" window is waiting behind your other windows. Find it with Alt+Tab and press OK, or close the install and carry on: an older Tesseract works fine.
3. **Install Ghostscript.** It is **not in winget**, so download and install it directly. This installs for your user only (no admin) and needs no restart:
   ```powershell
   $exe = "$env:TEMP\gs10081w64.exe"
   Invoke-WebRequest https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10081/gs10081w64.exe -OutFile $exe
   Start-Process $exe -ArgumentList '/S', "/D=$env:LOCALAPPDATA\Programs\gs\gs10.08.1" -Wait
   ```
   (Newer versions are listed at github.com/ArtifexSoftware/ghostpdl-downloads/releases; pick the file ending in `w64.exe` and adjust the version in the path.) Alternatively run the downloaded installer normally and click through it.
4. **Install OCRmyPDF:**
   ```powershell
   python -m pip install --user ocrmypdf
   ```
5. **Check, fix PATH, and get the best-quality language data.** From the Folio repository folder (or after downloading `docs\check-ocr.ps1`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File docs\check-ocr.ps1 -FixPath -DownloadBestData
   ```
   This:
   - finds Tesseract and Ghostscript even when they are not on PATH, and adds their folders to your **user** PATH;
   - downloads the `tessdata_best` files (`osd`, `nld`, `eng`) to `%LOCALAPPDATA%\Folio\tessdata` and copies Tesseract's `configs` next to them (Tesseract fails without those);
   - makes a backup of `%AppData%\Folio\settings.json` and sets `OcrTessdataPath` and `OcrLanguages` in it.

   Use `-Languages nld,eng,deu` to add more languages.
6. In a running Folio, open **Help → Setup check** and choose **Check again**. That also reads the new PATH. Or close Folio completely and open it again.
7. In Folio: **File → Import → Import document…** and pick a scanned PDF. It can take a minute or more per ten pages; Folio stays usable while it runs.
8. The imported text starts with an HTML comment saying it came from OCR. Check names, numbers, and tables against the original.

Run the script without switches any time to see what is still missing. It changes nothing unless you pass `-FixPath` or `-DownloadBestData`.

## Ghostscript in detail

- **Which one:** the 64-bit Windows build, from `winget` (above) or from the *AGPL release* download on ghostscript.com/releases/gsdnld.html (`gs10xxxw64.exe`).
- **Where it lands:** `C:\Program Files\gs\gs10.xx\bin\gswin64c.exe` (the version number changes).
- **Add it to PATH by hand** (if you do not use the script):
  1. Press the Windows key, type **environment variables**, open **Edit environment variables for your account**.
  2. Select **Path** → **Edit** → **New** → paste `C:\Program Files\gs\gs10.xx\bin` (use your real version folder) → **OK** on every dialog.
  3. Open a **new** PowerShell and check: `gswin64c --version` prints a version number.
- **Several versions installed:** point PATH at the newest one only.
- **Ghostscript installed for all users but PATH edit is blocked:** use the user PATH above; no admin is needed.

## Checking by hand

In a **new** PowerShell:

```powershell
gswin64c --version
tesseract --version
tesseract --list-langs
ocrmypdf --version
```

`tesseract --list-langs` should list `eng` and `nld`. If `ocrmypdf` is not found but pip said it installed, use the full path (`%APPDATA%\Python\Python312\Scripts\ocrmypdf.exe`) and set `OcrmypdfPath` (see below). Folio also looks in the Python `Scripts` folders on its own.

Try one file outside Folio first if something fails; the message is clearer there:

```powershell
ocrmypdf -l nld+eng --skip-text --deskew --rotate-pages --oversample 300 --output-type pdf scan.pdf scan-ocr.pdf
```

## What Folio runs

```
ocrmypdf -l nld+eng --skip-text --deskew --rotate-pages --oversample 300 --output-type pdf --optimize 0 in.pdf out.pdf
```

Pages that already have text are left alone (`--skip-text`). The result goes to a temporary folder and is deleted after import.

## Quality

Quality depends mostly on the language data and the scan:

- Use **tessdata_best** (step 5). The default "fast" models that ship with Tesseract are noticeably less accurate, especially on small print and older fonts.
- Scan at **300 dpi or higher**, straight, in grayscale or colour. Folio rasterises at 300 dpi (`--oversample 300`) for low-resolution inputs.
- Set the right languages: wrong or missing languages are the next biggest cause of bad text.

## Optional settings

Keys in `%AppData%\Folio\settings.json` are **case-sensitive**:

| Key | Meaning | Default |
|---|---|---|
| `OcrLanguages` | Tesseract codes joined with `+` | `nld+eng` |
| `OcrmypdfPath` | Full path to `ocrmypdf.exe` if it is not found automatically (remember to double the backslashes in JSON: `"C:\\Users\\you\\...\\ocrmypdf.exe"`) | empty |
| `OcrEngine` | `auto`, `ocrmypdf`, `marker` or `ollama` (see Automatic settings per PDF) | `auto` |
| `OcrExtractFigures` | Crop and link figures when using the Ollama engine | `true` |
| `OllamaUrl` / `OllamaVisionModel` | Ollama server and the vision model used for OCR | `http://localhost:11434` / `qwen2.5vl:7b` |
| `MarkerPath` | Full path to `marker_single.exe` if not found automatically | empty |
| `OcrTessdataPath` | Folder with `tessdata_best` files (must include `osd.traineddata`); sets `TESSDATA_PREFIX` for OCR runs only | empty (set by the script) |

The environment variable `FOLIO_OCRMYPDF` can also point at `ocrmypdf.exe`.

## Troubleshooting

| Message | Likely cause and fix |
|---|---|
| "OCR is not available (OCRmyPDF is not installed…)" | Step 4 not done, or Folio was not restarted afterwards. Run the check script. |
| "Ghostscript may be missing" | Ghostscript is not on PATH. Step 5 with `-FixPath`, or the manual PATH steps above. Restart Folio. |
| "Tesseract may be missing" | Tesseract is not on PATH. Step 5 with `-FixPath`. Restart Folio. |
| "Can't open hocr" / "TesseractConfigError" | The custom language-data folder lacks Tesseract's configs folder. Re-run step 5 with -DownloadBestData (it now copies them). |
| "A Tesseract language file … is missing" | A code in `OcrLanguages` is not installed in the folder Tesseract uses. Re-run step 5 with `-Languages`. |
| `pip install` fails building `pikepdf`, `Pillow` or similar | Your Python is too new. Install Python 3.12 (step 1) and use `py -3.12 -m pip install --user ocrmypdf`. |
| "OCR ran but found almost no text" | Very faint scan, or the wrong language. Try a better scan or set `OcrLanguages`. |
| Takes very long | Large scans. Folio stops OCR after 45 minutes. Split the PDF or lower its resolution. |

## When Tesseract is not good enough

For difficult layouts (multi-column pages, tables, handwriting), install Marker (below). Handwriting is still weak with every local engine; a cloud document-AI service or a vision model does better.

## Automatic settings per PDF

When you import a scanned PDF, Folio first profiles it (page count, how many pages have text or images, the resolution of the scans, rotated pages) and picks settings for that file:

- **Resolution:** scans under 300 dpi (or of unknown dpi) are oversampled to 300 dpi; sharper scans are left alone.
- **Deskew:** on for normal scans, skipped for very large clean scans (over 200 pages at 300 dpi or more), where it only costs time.
- **Page rotation:** always on.
- **Engine:** see `OcrEngine` below.

The choice is written into the comment at the top of the imported text, for example `OCR by OCRmyPDF - 12 pages, ~200 dpi; oversampling to 300 dpi`. The planner is a set of simple rules, not a guarantee; if a result is poor, set `OcrEngine` yourself.

## Optional: Marker (Surya) engine

Marker reads layout, columns, tables and equations and produces Markdown directly. It is slower and heavy (PyTorch, a few GB of models on first use), and best with an NVIDIA GPU. Its licence limits commercial use; it is fine for hobby and personal use.

```powershell
py -3.12 -m pip install --user marker-pdf
```

Then check that `marker_single` runs (`%APPDATA%\Python\Python312\Scripts\marker_single.exe`). Folio finds it automatically, or set `MarkerPath` / `FOLIO_MARKER`. The first run downloads the models. If Marker is missing or fails, Folio falls back to OCRmyPDF.

## Optional: local vision model through Ollama

If you already run [Ollama](https://ollama.com) on a GPU, Folio can read scanned pages with a vision model. Nothing leaves your machine, and there is no Python install.

```powershell
ollama pull qwen2.5vl:7b
```

Folio renders each page with Ghostscript (150 dpi), sends it to the model, and joins the answers into Markdown. It needs Ghostscript (see above) and Ollama running. On an 8 GB GPU `qwen2.5vl:7b` (about 6 GB) fits in memory; expect tens of seconds per page. Settings: `OllamaUrl` (default `http://localhost:11434`) and `OllamaVisionModel` (default `qwen2.5vl:7b`).

A vision model can invent or silently "correct" text, so treat the result as a draft: check names, numbers and tables against the original. The import is labelled with the model name. If Ollama is off, the model is not pulled, or a page fails, Folio falls back to OCRmyPDF.

### Figures and photos from scanned books

With the Ollama engine, Folio also keeps the pictures. For each page the model reports where the illustrations are; Folio crops them from a 200 dpi render of the page and links them in the text where they appear, as `![caption](Book_images/p012-fig1.png)`. If the model sees a figure but gives no usable box, Folio saves the whole page image instead, so a picture is not lost silently.

- While the text is unsaved, the images live in `%LocalAppData%\Folio\imports\...` and the preview shows them. Folio removes import folders older than 14 days.
- **Save As** (or saving to a library project) copies them into an `<name>_images` folder next to the `.md` file and fixes the links. Move the `.md` file and that folder together.
- Crops are only as good as the model's boxes: an edge can be a little tight or include a sliver of the caption. Turn the feature off with `"OcrExtractFigures": false`.
- OCRmyPDF and Marker do not extract figures in Folio (OCRmyPDF output is text only; Marker's image links are removed).

`OcrEngine` values: `auto` (default; see below), `ocrmypdf` (always Tesseract), `marker` (Marker first), `ollama` (vision model first, any length).

In `auto`, Folio picks the Ollama vision model for PDFs of up to 30 pages when it is available; then Marker (when installed and the document is short, or you have an NVIDIA GPU); otherwise OCRmyPDF.
