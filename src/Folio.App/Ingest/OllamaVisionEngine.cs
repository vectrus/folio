using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Folio.App.Ingest;

/// <summary>
/// OCR with a local vision model served by Ollama (for example qwen2.5vl). Pages are rendered to PNG with
/// Ghostscript, sent one at a time to the model, and the answers are joined into Markdown. Nothing leaves
/// the machine. A vision model can invent or "fix" text, so the output is labelled and must be checked
/// against the original. See docs/OCR-SETUP.md.
/// </summary>
public sealed class OllamaVisionEngine : IPdfOcrEngine, IOcrProgressSource
{
    public IProgress<ImportProgress>? Progress { get; set; }

    public const string DefaultUrl = "http://localhost:11434";
    public const string DefaultModel = "qwen2.5vl:7b";

    /// <summary>Renders a PDF to page images; replaced in tests.</summary>
    public delegate Task<IReadOnlyList<string>> PageRenderer(string pdfPath, string outputDir, CancellationToken ct);

    internal const string Prompt =
        "Transcribe this scanned page exactly as written into Markdown. Keep the original language; do not " +
        "translate or summarise. Keep headings, lists, and tables (as Markdown tables). Write numbers, names, " +
        "and dates character for character. If a word cannot be read, write [illegible]. Do not add " +
        "commentary and do not invent text. If the page is blank, reply with nothing.";

    private static readonly TimeSpan PerPageTimeout = TimeSpan.FromMinutes(15);

    private static readonly Regex Fence = new(
        @"^\s*```(?:markdown|md)?\s*\r?\n(?<body>[\s\S]*?)\r?\n```\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly string _baseUrl;
    private readonly string _model;
    private readonly string? _ghostscript;
    private readonly HttpClient _http;
    private readonly PageRenderer? _renderer;
    private readonly Lazy<bool> _available;

    public OllamaVisionEngine(
        string? baseUrl = null,
        string? model = null,
        string? ghostscriptPath = null,
        HttpMessageHandler? handler = null,
        PageRenderer? renderer = null)
    {
        _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultUrl : baseUrl.Trim()).TrimEnd('/');
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        _ghostscript = FindGhostscript(ghostscriptPath);
        _renderer = renderer;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _available = new Lazy<bool>(CheckAvailable);
    }

    public static OllamaVisionEngine FromSettings(AppSettings settings) =>
        new(settings.OllamaUrl, settings.OllamaVisionModel);

    public string Name => $"Ollama vision ({_model})";

    /// <summary>Ghostscript (or a test renderer) is present, Ollama answers, and the model is pulled.</summary>
    public bool IsAvailable => _available.Value;

    public static string? FindGhostscript(string? configured)
    {
        foreach (string name in new[] { "gswin64c", "gswin32c" })
        {
            string? found = ToolLocator.Find(configured, "FOLIO_GS", name);
            if (found is not null)
            {
                return found;
            }
        }

        // Per-user and system installs that did not make it onto PATH.
        foreach (string root in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "gs"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "gs"),
                 })
        {
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                foreach (string version in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.Ordinal))
                {
                    string candidate = Path.Combine(version, "bin", "gswin64c.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
                // Best effort lookup.
            }
        }

        return null;
    }

    // ---- Pure helpers (tested) ----

    /// <summary>True when the /api/tags JSON lists the model (a bare name also matches ":latest").</summary>
    public static bool ModelListed(string tagsJson, string model)
    {
        try
        {
            using var doc = JsonDocument.Parse(tagsJson);
            if (!doc.RootElement.TryGetProperty("models", out JsonElement models) ||
                models.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            string wanted = model.Contains(':', StringComparison.Ordinal) ? model : model + ":latest";
            foreach (JsonElement entry in models.EnumerateArray())
            {
                string? name = entry.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
                if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            // Not Ollama, or a broken answer.
        }

        return false;
    }

    internal static string BuildChatBody(string model, string imageBase64) =>
        JsonSerializer.Serialize(new
        {
            model,
            stream = false,
            keep_alive = "10m",
            options = new { temperature = 0, num_ctx = 8192 },
            messages = new[]
            {
                new { role = "user", content = Prompt, images = new[] { imageBase64 } },
            },
        });

    /// <summary>Reads message.content from an /api/chat answer; throws with Ollama's message on an error body.</summary>
    internal static string ParseChatContent(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("error", out JsonElement error))
        {
            throw new InvalidOperationException(error.GetString() ?? "Ollama returned an error.");
        }

        return doc.RootElement.TryGetProperty("message", out JsonElement message) &&
               message.TryGetProperty("content", out JsonElement content)
            ? content.GetString() ?? string.Empty
            : string.Empty;
    }

    /// <summary>Models often wrap the answer in a ```markdown fence; remove it.</summary>
    internal static string StripFence(string text)
    {
        Match m = Fence.Match(text ?? string.Empty);
        return (m.Success ? m.Groups["body"].Value : text ?? string.Empty).Trim();
    }

    // ---- Work ----

    private bool CheckAvailable()
    {
        if (_renderer is null && _ghostscript is null)
        {
            return false;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            string json = Task.Run(async () =>
            {
                using HttpResponseMessage response = await _http.GetAsync(_baseUrl + "/api/tags", cts.Token);
                return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cts.Token) : string.Empty;
            }).GetAwaiter().GetResult();
            return ModelListed(json, _model);
        }
        catch
        {
            return false;
        }
    }

    public async Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return new OcrOutcome(
                false,
                null,
                $"Ollama is not reachable at {_baseUrl}, the model {_model} is not pulled, or Ghostscript is missing.",
                EngineName: Name);
        }

        string workDir = Path.Combine(Path.GetTempPath(), "Folio", "ollama", Guid.NewGuid().ToString("N"));
        string imageDir = Path.Combine(workDir, "pages");
        Directory.CreateDirectory(imageDir);

        try
        {
            Progress?.Report(new ImportProgress("Rendering the PDF pages to images…"));
            IReadOnlyList<string> pages = _renderer is not null
                ? await _renderer(pdfPath, imageDir, cancellationToken)
                : await RenderWithGhostscriptAsync(pdfPath, imageDir, cancellationToken);
            if (pages.Count == 0)
            {
                CleanupQuietly(workDir);
                return new OcrOutcome(false, null, "Could not render any page of the PDF to an image.", EngineName: Name);
            }

            var markdown = new StringBuilder();
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < pages.Count; i++)
            {
                Progress?.Report(new ImportProgress(
                    $"Reading page {i + 1} of {pages.Count} with {_model} on your GPU" +
                    ProgressText.Remaining(clock.Elapsed, i, pages.Count) + "…",
                    (double)i / pages.Count));
                string text;
                try
                {
                    text = await RecogniseAsync(pages[i], cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    CleanupQuietly(workDir);
                    return new OcrOutcome(
                        false,
                        null,
                        $"Page {i + 1} of {pages.Count} failed: {ex.Message}",
                        EngineName: Name);
                }

                if (text.Length > 0)
                {
                    if (markdown.Length > 0)
                    {
                        markdown.Append("\n\n");
                    }

                    markdown.Append(text);
                }
            }

            Progress?.Report(new ImportProgress("All pages read. Finishing…", 1.0));
            string mdPath = Path.Combine(workDir, "ocr.md");
            await File.WriteAllTextAsync(mdPath, markdown.ToString(), Encoding.UTF8, cancellationToken);
            return new OcrOutcome(true, null, null, mdPath, workDir, Name);
        }
        catch (OperationCanceledException)
        {
            CleanupQuietly(workDir);
            throw;
        }
        catch (Exception ex)
        {
            CleanupQuietly(workDir);
            return new OcrOutcome(false, null, $"Could not run Ollama OCR: {ex.Message}", EngineName: Name);
        }
    }

    private async Task<string> RecogniseAsync(string imagePath, CancellationToken cancellationToken)
    {
        string base64 = Convert.ToBase64String(await File.ReadAllBytesAsync(imagePath, cancellationToken));
        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/api/chat")
        {
            Content = new StringContent(BuildChatBody(_model, base64), Encoding.UTF8, "application/json"),
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PerPageTimeout);
        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token);
            string body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                string detail;
                try { detail = ParseChatContent(body); }
                catch (Exception ex) { detail = ex.Message; }
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {detail}");
            }

            return StripFence(ParseChatContent(body));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("the model took longer than 15 minutes");
        }
    }

    private async Task<IReadOnlyList<string>> RenderWithGhostscriptAsync(
        string pdfPath,
        string imageDir,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(_ghostscript!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (string arg in new[]
                 {
                     "-dBATCH", "-dNOPAUSE", "-dSAFER", "-dQUIET",
                     "-sDEVICE=png16m", "-r150", "-dTextAlphaBits=4", "-dGraphicsAlphaBits=4",
                     "-sOutputFile=" + Path.Combine(imageDir, "page-%04d.png"),
                     pdfPath,
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        return Directory.GetFiles(imageDir, "page-*.png").OrderBy(p => p, StringComparer.Ordinal).ToList();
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
