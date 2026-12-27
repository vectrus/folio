<#
.SYNOPSIS
  Checks (and optionally fixes) the Windows OCR setup that Folio uses for scanned PDFs.

.DESCRIPTION
  Looks for Python, Tesseract, Ghostscript and OCRmyPDF, and for the Tesseract language files.
  Nothing is changed unless you pass a switch.

  -FixPath             Add the Tesseract and Ghostscript folders to your USER PATH (no admin needed).
  -DownloadBestData    Download the high-quality tessdata_best files (osd + languages) to
                       %LOCALAPPDATA%\Folio\tessdata and point Folio at them (OcrTessdataPath in settings.json;
                       a backup of settings.json is made first).
  -Languages           Tesseract language codes, default nld, eng.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File check-ocr.ps1
  powershell -ExecutionPolicy Bypass -File check-ocr.ps1 -FixPath -DownloadBestData
#>
param(
    [switch]$FixPath,
    [switch]$DownloadBestData,
    [string[]]$Languages = @('nld', 'eng')
)

$ok = $true
function Say($status, $text) {
    $color = @{ OK = 'Green'; MISSING = 'Red'; WARN = 'Yellow'; INFO = 'Cyan' }[$status]
    Write-Host ("[{0}] {1}" -f $status, $text) -ForegroundColor $color
}

function Find-Exe($names, $globs) {
    foreach ($n in $names) {
        $cmd = Get-Command $n -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd) { return @{ Path = $cmd.Source; OnPath = $true } }
    }
    foreach ($g in $globs) {
        $hit = Get-ChildItem $g -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
        if ($hit) { return @{ Path = $hit.FullName; OnPath = $false } }
    }
    return $null
}

function Add-UserPath($dir) {
    $current = [string][Environment]::GetEnvironmentVariable('Path', 'User')
    if (($current -split ';') -notcontains $dir) {
        [Environment]::SetEnvironmentVariable('Path', ($current.TrimEnd(';') + ';' + $dir), 'User')
        $env:Path += ';' + $dir
        Say 'OK' "Added to your user PATH: $dir"
    }
}

# --- Python ---
$py = Find-Exe @('python', 'py') @("$env:LOCALAPPDATA\Programs\Python\Python3*\python.exe")
if ($py) { Say 'OK' "Python: $($py.Path)" } else {
    Say 'MISSING' 'Python. Install: winget install -e --id Python.Python.3.12  (tick "Add to PATH" if you use the python.org installer)'
    $ok = $false
}

# --- Tesseract ---
$tess = Find-Exe @('tesseract') @('C:\Program Files\Tesseract-OCR\tesseract.exe', 'C:\Program Files (x86)\Tesseract-OCR\tesseract.exe', "$env:LOCALAPPDATA\Programs\Tesseract-OCR\tesseract.exe")
if (-not $tess) {
    Say 'MISSING' 'Tesseract. Install: winget install -e --id UB-Mannheim.TesseractOCR'
    $ok = $false
} elseif ($tess.OnPath) {
    Say 'OK' "Tesseract: $($tess.Path)"
} else {
    Say 'WARN' "Tesseract is installed ($($tess.Path)) but not on PATH."
    if ($FixPath) { Add-UserPath (Split-Path $tess.Path) } else { Say 'INFO' 'Run this script again with -FixPath.'; $ok = $false }
}

# --- Ghostscript ---
$gs = Find-Exe @('gswin64c', 'gswin32c') @('C:\Program Files\gs\gs*\bin\gswin64c.exe', 'C:\Program Files (x86)\gs\gs*\bin\gswin32c.exe', "$env:LOCALAPPDATA\Programs\gs\gs*\bin\gswin64c.exe")
if (-not $gs) {
    Say 'MISSING' 'Ghostscript (not in winget). Install the 64-bit version from https://ghostscript.com/releases/gsdnld.html, or use Help > Setup check in Folio.'
    $ok = $false
} elseif ($gs.OnPath) {
    Say 'OK' "Ghostscript: $($gs.Path)"
} else {
    Say 'WARN' "Ghostscript is installed ($($gs.Path)) but its bin folder is not on PATH. OCRmyPDF needs gswin64c on PATH."
    if ($FixPath) { Add-UserPath (Split-Path $gs.Path) } else { Say 'INFO' 'Run this script again with -FixPath.'; $ok = $false }
}

# --- OCRmyPDF ---
$ocr = Find-Exe @('ocrmypdf') @("$env:LOCALAPPDATA\Programs\Python\Python3*\Scripts\ocrmypdf.exe", "$env:APPDATA\Python\Python3*\Scripts\ocrmypdf.exe", "C:\Python3*\Scripts\ocrmypdf.exe", "C:\Program Files\Python3*\Scripts\ocrmypdf.exe")
if ($ocr) { Say 'OK' "OCRmyPDF: $($ocr.Path)" } else {
    Say 'MISSING' 'OCRmyPDF. Install: python -m pip install --user ocrmypdf'
    $ok = $false
}

# --- Language data ---
$bestDir = Join-Path $env:LOCALAPPDATA 'Folio\tessdata'
if ($DownloadBestData) {
    New-Item -ItemType Directory -Force -Path $bestDir | Out-Null
    foreach ($lang in (@('osd') + $Languages)) {
        $target = Join-Path $bestDir "$lang.traineddata"
        if (Test-Path $target) { Say 'OK' "Already present: $target"; continue }
        $url = "https://github.com/tesseract-ocr/tessdata_best/raw/main/$lang.traineddata"
        Say 'INFO' "Downloading $url"
        try { Invoke-WebRequest -Uri $url -OutFile $target -UseBasicParsing } catch {
            Say 'MISSING' "Could not download $lang ($($_.Exception.Message))"; $ok = $false
        }
    }

    # tessdata_best has only language files. Tesseract also needs its config files (hocr, pdf, ...)
    # next to them, so copy those from the installed Tesseract.
    if ($tess) {
        $installedData = Join-Path (Split-Path $tess.Path) 'tessdata'
        foreach ($item in @('configs', 'tessconfigs', 'pdf.ttf')) {
            $src = Join-Path $installedData $item
            if (Test-Path $src) {
                Copy-Item $src $bestDir -Recurse -Force
            } else {
                Say 'WARN' "Could not find $src to copy; Tesseract may fail with 'Can't open hocr'."
            }
        }
        Say 'OK' 'Copied Tesseract config files next to the language data.'
    } else {
        Say 'WARN' 'Tesseract not found, so its config files were not copied. Install Tesseract and run again.'
        $ok = $false
    }

    # Point Folio at the folder (backup first). Keys are case-sensitive.
    $settingsPath = Join-Path $env:APPDATA 'Folio\settings.json'
    New-Item -ItemType Directory -Force -Path (Split-Path $settingsPath) | Out-Null
    if (Test-Path $settingsPath) {
        $backup = "$settingsPath.bak-$(Get-Date -Format yyyyMMdd-HHmmss)"
        Copy-Item $settingsPath $backup
        Say 'INFO' "Backed up settings to $backup"
        $json = Get-Content $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    } else {
        $json = [pscustomobject]@{}
    }
    $json | Add-Member -NotePropertyName OcrTessdataPath -NotePropertyValue $bestDir -Force
    $json | Add-Member -NotePropertyName OcrLanguages -NotePropertyValue ($Languages -join '+') -Force
    [IO.File]::WriteAllText($settingsPath, ($json | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
    Say 'OK' "Folio will use tessdata_best from $bestDir with languages $($Languages -join '+')"
}

$haveBest = Test-Path (Join-Path $bestDir 'osd.traineddata')
if ($haveBest) { Say 'OK' "High-quality language data: $bestDir" }
elseif ($tess) {
    Say 'WARN' 'Using the default (fast) Tesseract language data. For best quality run with -DownloadBestData.'
}

Write-Host ''
if ($ok) {
    Say 'OK' 'Everything needed is installed. Close and reopen Folio (it reads PATH when it starts), then import a scanned PDF.'
} else {
    Say 'WARN' 'Fix the items above, then run this script again. After changing PATH, close and reopen Folio.'
}
