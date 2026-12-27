using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Ingest;

/// <summary>
/// OCR through Marker (marker-pdf, built on the Surya models): scanned PDF in, Markdown out, with
/// layout, columns, headings, and tables. Local and strong, but slow on CPU and the first run downloads
/// large models. Marker has commercial-use licence conditions; check them if you use it for work.
/// See Help → Setup check.
/// </summary>
public sealed class MarkerEngine : IPdfOcrEngine, IOcrProgressSource
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(90);

    private static readonly Regex ImageLine = new(
        @"^[ \t]*!\[[^\]]*\]\([^)]*\)[ \t]*\r?\n?",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private readonly string? _exePath;

    public MarkerEngine(string? configuredExePath = null)
    {
        _exePath = FindExecutable(configuredExePath);
    }

    public static MarkerEngine FromSettings(AppSettings settings) => new(settings.MarkerPath);

    public bool IsAvailable => _exePath is not null;

    public string Name => "Marker (Surya)";

    public string? ExecutablePath => _exePath;

    public IProgress<ImportProgress>? Progress { get; set; }

    public static string? FindExecutable(string? configured) =>
        ToolLocator.Find(configured, "FOLIO_MARKER", "marker_single");

    internal static IReadOnlyList<string> BuildArguments(string input, string outputDir) => new[]
    {
        input,
        "--output_dir", outputDir,
    };

    /// <summary>Marker writes image files next to the Markdown and links them; those links would be broken here.</summary>
    public static string CleanMarkdown(string markdown) =>
        ImageLine.Replace(markdown ?? string.Empty, string.Empty).Trim();

    /// <summary>Marker writes &lt;out&gt;/&lt;name&gt;/&lt;name&gt;.md; take the first Markdown file found.</summary>
    public static string? FindMarkdownOutput(string outputDir)
    {
        try
        {
            return Directory.Exists(outputDir)
                ? Directory.EnumerateFiles(outputDir, "*.md", SearchOption.AllDirectories)
                    .OrderBy(p => p.Length)
                    .FirstOrDefault()
                : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
    {
        if (_exePath is null)
        {
            return new OcrOutcome(false, null, "Marker was not found.", EngineName: Name);
        }

        string workDir = Path.Combine(Path.GetTempPath(), "Folio", "marker", Guid.NewGuid().ToString("N"));
        string outDir = Path.Combine(workDir, "out");
        Progress?.Report(new ImportProgress(
            "Reading the document with Marker (Surya). The first run downloads models and large files take a long time; this window stays open until it is done."));
        Directory.CreateDirectory(outDir);

        var psi = new ProcessStartInfo(_exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string arg in BuildArguments(pdfPath, outDir))
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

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

                return new OcrOutcome(false, null, "Marker timed out after 90 minutes.", EngineName: Name);
            }

            string? markdown = FindMarkdownOutput(outDir);
            if (process.ExitCode != 0 || markdown is null)
            {
                string detail = Tail(stderr.ToString(), 600);
                CleanupQuietly(workDir);
                return new OcrOutcome(
                    false,
                    null,
                    $"Marker failed (exit {process.ExitCode}). {detail}".Trim(),
                    EngineName: Name);
            }

            return new OcrOutcome(true, null, null, markdown, workDir, Name);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CleanupQuietly(workDir);
            return new OcrOutcome(false, null, $"Could not run Marker: {ex.Message}", EngineName: Name);
        }
    }

    private static string Tail(string text, int max)
    {
        string t = text.Trim();
        return t.Length <= max ? t : "…" + t[^max..];
    }

    private static void CleanupQuietly(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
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

/// <summary>Tries the first available engine; if it is missing or fails, tries the second.</summary>
public sealed class FallbackOcrEngine : IPdfOcrEngine, IOcrProgressSource
{
    private readonly IPdfOcrEngine _first;
    private readonly IPdfOcrEngine _second;
    private IProgress<ImportProgress>? _progress;

    public IProgress<ImportProgress>? Progress
    {
        get => _progress;
        set
        {
            _progress = value;
            if (_first is IOcrProgressSource a)
            {
                a.Progress = value;
            }

            if (_second is IOcrProgressSource b)
            {
                b.Progress = value;
            }
        }
    }

    public FallbackOcrEngine(IPdfOcrEngine first, IPdfOcrEngine second)
    {
        _first = first ?? throw new ArgumentNullException(nameof(first));
        _second = second ?? throw new ArgumentNullException(nameof(second));
    }

    public bool IsAvailable => _first.IsAvailable || _second.IsAvailable;

    public string Name => _first.IsAvailable ? $"{_first.Name}, then {_second.Name}" : _second.Name;

    public async Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
    {
        string? firstError = null;
        if (_first.IsAvailable)
        {
            OcrOutcome first = await _first.OcrAsync(pdfPath, cancellationToken);
            if (first.Success)
            {
                return first with { EngineName = first.EngineName ?? _first.Name };
            }

            firstError = $"{_first.Name}: {first.Error}";
            _progress?.Report(new ImportProgress($"{_first.Name} did not work; trying {_second.Name} instead…"));
        }

        if (!_second.IsAvailable)
        {
            return new OcrOutcome(false, null, firstError ?? "No OCR engine is available.");
        }

        OcrOutcome second = await _second.OcrAsync(pdfPath, cancellationToken);
        if (second.Success)
        {
            return second with { EngineName = second.EngineName ?? _second.Name };
        }

        string error = firstError is null ? second.Error ?? string.Empty : $"{firstError} | {_second.Name}: {second.Error}";
        return new OcrOutcome(false, null, error);
    }
}

public static class OcrEngineFactory
{
    public const string OcrMyPdf = "ocrmypdf";
    public const string Marker = "marker";
    public const string Ollama = "ollama";
    public const string Auto = "auto";

    /// <summary>Unknown values mean "auto": Folio judges the engine per PDF.</summary>
    public static string Normalize(string? value)
    {
        string v = (value ?? string.Empty).Trim().ToLowerInvariant();
        return v is OcrMyPdf or Marker or Ollama ? v : Auto;
    }

    /// <summary>Builds the engine for one PDF from its plan. Marker plans fall back to OCRmyPDF if Marker fails.</summary>
    public static IPdfOcrEngine Create(AppSettings settings, OcrPlan plan)
    {
        var ocrmypdf = OcrmypdfEngine.FromSettings(settings, plan.Ocrmypdf);
        return plan.PreferredEngine switch
        {
            Marker => new FallbackOcrEngine(MarkerEngine.FromSettings(settings), ocrmypdf),
            Ollama => new FallbackOcrEngine(OllamaVisionEngine.FromSettings(settings), ocrmypdf),
            _ => ocrmypdf,
        };
    }
}