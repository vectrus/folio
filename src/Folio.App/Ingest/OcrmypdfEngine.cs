using System.Diagnostics;
using System.IO;
using System.Text;

namespace Folio.App.Ingest;

public sealed record OcrOutcome(
    bool Success,
    string? OutputPdfPath,
    string? Error,
    string? OutputMarkdownPath = null,
    string? WorkDirectory = null,
    string? EngineName = null,
    string? ImagesDirectory = null);

/// <summary>Adds a text layer to an image-only PDF. Implementations must never run without being asked to import.</summary>
public interface IPdfOcrEngine
{
    bool IsAvailable { get; }

    string Name { get; }

    Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default);
}

/// <summary>Engine used when OCR is off or not installed.</summary>
public sealed class NoOcrEngine : IPdfOcrEngine
{
    public bool IsAvailable => false;

    public string Name => "none";

    public Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new OcrOutcome(false, null, "OCR is not available."));
}

/// <summary>
/// OCR through an installed OCRmyPDF (which drives Tesseract and Ghostscript). Folio bundles nothing:
/// quality depends on the Tesseract language data you installed (use tessdata_best).
/// See Help → Setup check.
/// </summary>
public sealed class OcrmypdfEngine : IPdfOcrEngine, IOcrProgressSource
{
    public const string DefaultLanguages = "nld+eng";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(45);

    private readonly string? _exePath;
    private readonly string _languages;
    private readonly string? _tessdataPath;
    private readonly OcrmypdfOptions _options;

    public OcrmypdfEngine(
        string? configuredExePath = null,
        string? languages = null,
        string? tessdataPath = null,
        OcrmypdfOptions? options = null)
    {
        _options = options ?? new OcrmypdfOptions();
        _exePath = FindExecutable(configuredExePath);
        _languages = SanitizeLanguages(languages);
        _tessdataPath = string.IsNullOrWhiteSpace(tessdataPath) ? null : tessdataPath.Trim();
    }

    public static OcrmypdfEngine FromSettings(AppSettings settings, OcrmypdfOptions? options = null) =>
        new(settings.OcrmypdfPath, settings.OcrLanguages, settings.OcrTessdataPath, options);

    public bool IsAvailable => _exePath is not null;

    public string Name => "OCRmyPDF";

    public IProgress<ImportProgress>? Progress { get; set; }

    public string? ExecutablePath => _exePath;

    public static string SanitizeLanguages(string? languages)
    {
        string value = (languages ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return DefaultLanguages;
        }

        // Tesseract codes are letters, digits, underscore, joined by '+'. Reject anything else.
        foreach (char c in value)
        {
            if (!(char.IsLetterOrDigit(c) || c is '_' or '+'))
            {
                return DefaultLanguages;
            }
        }

        return value;
    }

    internal static IReadOnlyList<string> BuildArguments(string languages, string input, string output) =>
        BuildArguments(languages, input, output, new OcrmypdfOptions());

    internal static IReadOnlyList<string> BuildArguments(
        string languages,
        string input,
        string output,
        OcrmypdfOptions options)
    {
        var args = new List<string> { "-l", languages, "--skip-text" };
        if (options.Deskew)
        {
            args.Add("--deskew");
        }

        if (options.RotatePages)
        {
            args.Add("--rotate-pages");
        }

        if (options.Oversample > 0)
        {
            args.Add("--oversample");
            args.Add(options.Oversample.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        args.AddRange(new[] { "--output-type", "pdf", "--optimize", "0", input, output });
        return args;
    }

    public static string? FindExecutable(string? configured) =>
        ToolLocator.Find(configured, "FOLIO_OCRMYPDF", "ocrmypdf");
    public async Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
    {
        if (_exePath is null)
        {
            return new OcrOutcome(false, null, "OCRmyPDF was not found.");
        }

        string workDir = Path.Combine(Path.GetTempPath(), "Folio", "ocr", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        string output = Path.Combine(workDir, "ocr.pdf");
        Progress?.Report(new ImportProgress(
            "Recognising text with OCRmyPDF (Tesseract). Large scans can take many minutes; this window stays open until it is done."));

        var psi = new ProcessStartInfo(_exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string arg in BuildArguments(_languages, pdfPath, output, _options))
        {
            psi.ArgumentList.Add(arg);
        }

        if (_tessdataPath is not null)
        {
            psi.Environment["TESSDATA_PREFIX"] = _tessdataPath;
        }

        // Installed but not on PATH is common on Windows; OCRmyPDF only looks at PATH.
        psi.Environment["PATH"] = ToolLocator.AppendToPath(
            Environment.GetEnvironmentVariable("PATH"),
            new[]
            {
                Path.GetDirectoryName(ToolLocator.FindTesseract()),
                Path.GetDirectoryName(OllamaVisionEngine.FindGhostscript(null)),
            });

        try
        {
            using var process = new Process { StartInfo = psi };
            var stderr = new StringBuilder();
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    stderr.AppendLine(e.Data);
                }
            };
            process.OutputDataReceived += (_, _) => { };

            process.Start();
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                CleanupQuietly(workDir);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return new OcrOutcome(false, null, "OCR timed out after 45 minutes.");
            }

            if (process.ExitCode != 0 || !File.Exists(output))
            {
                string detail = Tail(stderr.ToString(), 600);
                CleanupQuietly(workDir);
                return new OcrOutcome(
                    false,
                    null,
                    $"OCRmyPDF failed (exit {process.ExitCode}). {Hint(detail)}".Trim());
            }

            return new OcrOutcome(true, output, null, EngineName: Name);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CleanupQuietly(workDir);
            return new OcrOutcome(false, null, $"Could not run OCRmyPDF: {ex.Message}");
        }
    }

    public static void CleanupOutput(string? outputPdfPath)
    {
        if (string.IsNullOrWhiteSpace(outputPdfPath))
        {
            return;
        }

        CleanupQuietly(Path.GetDirectoryName(outputPdfPath));
    }

    private static string Hint(string stderr)
    {
        if (stderr.Contains("tesseract", StringComparison.OrdinalIgnoreCase) &&
            stderr.Contains("not", StringComparison.OrdinalIgnoreCase))
        {
            return "Tesseract may be missing or not on PATH. " + stderr;
        }

        if (stderr.Contains("ghostscript", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("gswin64c", StringComparison.OrdinalIgnoreCase))
        {
            return "Ghostscript may be missing or not on PATH. " + stderr;
        }

        if (stderr.Contains("language data", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("traineddata", StringComparison.OrdinalIgnoreCase))
        {
            return "A Tesseract language file (e.g. nld, eng) is missing. " + stderr;
        }

        return stderr;
    }

    private static string Tail(string text, int max)
    {
        string t = text.Trim();
        return t.Length <= max ? t : "…" + t[^max..];
    }

    private static void CleanupQuietly(string? dir)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup is best effort.
        }
    }
}
