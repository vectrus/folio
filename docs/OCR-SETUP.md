# OCR setup (scanned PDFs) — Windows

Folio does not bundle OCR. If **OCRmyPDF** is installed, Folio uses it automatically when you import a PDF that has no text layer. Without it, scanned PDFs are refused with a clear message. OCR only runs when you import a file; Folio never OCRs in the background and never changes your original PDF.

OCRmyPDF needs three other programs. All of them must be reachable from PATH:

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
6. **Close Folio completely and open it again.** Programs read PATH when they start, so a running Folio does not see the change.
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

For difficult layouts (multi-column pages, tables, handwriting), use a stronger engine outside Folio (a cloud document-AI service, a vision model, or a local tool such as Surya or Marker), then import the resulting text-layer PDF or Markdown.
