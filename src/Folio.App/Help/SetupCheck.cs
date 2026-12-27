using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Folio.App.Ingest;
using Microsoft.Web.WebView2.Core;

namespace Folio.App.Help;

public enum SetupState
{
    Ready,

    /// <summary>Present, but something still has to be done.</summary>
    Attention,

    Missing,
}

/// <summary>One line of the setup check: what it is, whether it is there, and how to get it.</summary>
public sealed record SetupItem(
    string Id,
    string Name,
    string Purpose,
    SetupState State,
    string Detail,
    string? Command = null,
    string? DownloadUrl = null)
{
    public string StateText => State switch
    {
        SetupState.Ready => "Installed",
        SetupState.Attention => "Needs attention",
        _ => "Not installed",
    };

    public bool HasCommand => Command is not null;

    public string ActionText =>
        Id == "ollama-server" ? "Start…"
        : Id is "languages" or "ollama-models" or "ollama-vision" ? "Download…"
        : "Install…";

    public bool HasDownload => DownloadUrl is not null;
}

public sealed record SetupGroup(string Title, string Summary, string HelpTopic, IReadOnlyList<SetupItem> Items);

/// <summary>What the check needs from the machine; replaced in tests.</summary>
public interface ISetupProbe
{
    string? Find(string tool);

    /// <summary>First line of the version output, or null when the program does not run.</summary>
    string? Run(string exePath, params string[] arguments);

    bool FileExists(string path);

    /// <summary>Body of a local web request, or null when nothing answers.</summary>
    string? Get(string url);

    string? WebViewVersion();
}

/// <summary>Looks for every optional program Folio can use. Reads only; it never installs or changes anything.</summary>
public static class SetupCheck
{
    private static readonly Regex SafeModelName = new(@"^[A-Za-z0-9][A-Za-z0-9._:/-]*$", RegexOptions.Compiled);

    public const string GhostscriptCommand =
        "$exe = \"$env:TEMP\\gs10081w64.exe\"\n" +
        "Invoke-WebRequest https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10081/gs10081w64.exe -OutFile $exe\n" +
        "if ((Get-FileHash $exe -Algorithm SHA256).Hash -ne 'E661BFBBBBBD3935A5B6F26DD5E5856E3B1434288178A1132BE1CDD5FC28ADB8') { Remove-Item $exe; throw 'The download differs from the published file. Nothing was installed.' }\n" +
        "Start-Process $exe -ArgumentList '/S', \"/D=$env:LOCALAPPDATA\\Programs\\gs\\gs10.08.1\" -Wait";

    public static Task<IReadOnlyList<SetupGroup>> RunAsync(AppSettings settings) =>
        Task.Run(() =>
        {
            ToolLocator.RefreshPath();
            return Run(settings, new SystemSetupProbe(settings));
        });

    public static IReadOnlyList<SetupGroup> Run(AppSettings settings, ISetupProbe probe) => new[]
    {
        CheckOcr(settings, probe),
        CheckOllama(settings, probe),
        CheckDocuments(probe),
    };

    private static SetupGroup CheckOcr(AppSettings settings, ISetupProbe probe)
    {
        string? python = probe.Find("python");
        string? pythonVersion = python is null ? null : probe.Run(python, "--version");
        bool hasPython = pythonVersion is not null;
        string? tesseract = probe.Find("tesseract");
        string? ghostscript = probe.Find("ghostscript");
        string? ocrmypdf = probe.Find("ocrmypdf");
        string? marker = probe.Find("marker");
        const string pythonFirst = "Install Python first, then check again.";

        SetupItem languages = CheckLanguages(settings, probe, tesseract);
        var items = new List<SetupItem>
        {
            Tool("tesseract", "Tesseract", "Recognises the letters on a scanned page.", tesseract,
                tesseract is null ? null : probe.Run(tesseract, "--version"),
                "winget install -e --id UB-Mannheim.TesseractOCR",
                "https://github.com/UB-Mannheim/tesseract/wiki"),
            Tool("ghostscript", "Ghostscript", "Turns PDF pages into images for OCR.", ghostscript,
                ghostscript is null ? null : probe.Run(ghostscript, "--version"),
                GhostscriptCommand,
                "https://ghostscript.com/releases/gsdnld.html"),
            hasPython
                ? new SetupItem("python", "Python", "Needed to install and run OCRmyPDF.", SetupState.Ready, Describe(pythonVersion, python))
                : new SetupItem("python", "Python", "Needed to install and run OCRmyPDF.", SetupState.Missing, "Not found.",
                    "winget install -e --id Python.Python.3.12", "https://www.python.org/downloads/windows/"),
            ocrmypdf is not null
                ? new SetupItem("ocrmypdf", "OCRmyPDF", "Drives Tesseract and adds the text to the page.", SetupState.Ready,
                    Describe(probe.Run(ocrmypdf, "--version"), ocrmypdf))
                : new SetupItem("ocrmypdf", "OCRmyPDF", "Drives Tesseract and adds the text to the page.", SetupState.Missing,
                    hasPython ? "Not found." : pythonFirst,
                    hasPython ? $"& '{python!.Replace("'", "''")}' -m pip install --user ocrmypdf" : null,
                    "https://ocrmypdf.readthedocs.io/en/latest/installation.html"),
            languages,
            marker is not null
                ? new SetupItem("marker", "Marker (extra)", "Better at columns and tables. Large and slow without a graphics card.", SetupState.Ready, marker)
                : new SetupItem("marker", "Marker (extra)",
                    "Better at columns and tables. Large and slow without a graphics card. Its licence limits commercial use.",
                    SetupState.Missing,
                    hasPython ? "Not found. Folio works without it." : pythonFirst,
                    hasPython ? $"& '{python!.Replace("'", "''")}' -m pip install --user marker-pdf" : null,
                    "https://github.com/datalab-to/marker"),
        };

        bool ready = tesseract is not null && ghostscript is not null && ocrmypdf is not null;
        string summary = !ready
            ? "Scanned PDFs cannot be read with Tesseract yet. PDFs that already contain text import without any of this."
            : languages.State == SetupState.Ready
                ? "Ready. Folio uses this only for PDFs without a text layer."
                : "The programs are there, but the language data needs attention.";
        return new SetupGroup("Scanned PDFs (OCR)", summary, "ocr", items);
    }

    private static SetupItem CheckLanguages(AppSettings settings, ISetupProbe probe, string? tesseract)
    {
        const string name = "Tesseract language data";
        const string purpose = "The languages Tesseract can read. The \"best\" files are clearly more accurate.";
        const string url = "https://github.com/tesseract-ocr/tessdata_best";
        string[] codes = OcrmypdfEngine.SanitizeLanguages(settings.OcrLanguages)
            .Split('+', StringSplitOptions.RemoveEmptyEntries);
        bool custom = !string.IsNullOrWhiteSpace(settings.OcrTessdataPath);
        string? folder = custom
            ? settings.OcrTessdataPath.Trim()
            : tesseract is null ? null : Path.Combine(Path.GetDirectoryName(tesseract)!, "tessdata");
        string script = Path.Combine(AppContext.BaseDirectory, "Assets", "setup", "check-ocr.ps1");
        string? command = tesseract is not null && probe.FileExists(script)
            ? $"& '{script.Replace("'", "''", StringComparison.Ordinal)}' -FixPath -DownloadBestData -Languages {string.Join(",", codes)}"
            : null;

        if (folder is null)
        {
            return new SetupItem("languages", name, purpose, SetupState.Missing, "Install Tesseract first, then check again.", null, url);
        }

        string[] missing = codes.Append("osd")
            .Where(code => !probe.FileExists(Path.Combine(folder, code + ".traineddata")))
            .ToArray();
        if (missing.Length > 0)
        {
            return new SetupItem("languages", name, purpose, SetupState.Attention,
                $"Missing: {string.Join(", ", missing)} (in {folder}).", command, url);
        }

        return custom
            ? new SetupItem("languages", name, purpose, SetupState.Ready, $"{string.Join(", ", codes)} in {folder}")
            : new SetupItem("languages", name, purpose, SetupState.Ready,
                $"{string.Join(", ", codes)}, standard quality. Download the best files for better results.", command, url);
    }

    private static SetupGroup CheckOllama(AppSettings settings, ISetupProbe probe)
    {
        string url = (string.IsNullOrWhiteSpace(settings.OllamaUrl) ? OllamaVisionEngine.DefaultUrl : settings.OllamaUrl.Trim()).TrimEnd('/');
        string vision = string.IsNullOrWhiteSpace(settings.OllamaVisionModel)
            ? OllamaVisionEngine.DefaultModel
            : settings.OllamaVisionModel.Trim();
        bool local = AppSettings.IsLoopbackAddress(url);
        string? program = probe.Find("ollama");
        string? version = ReadVersion(probe.Get(url + "/api/version"));
        string? tags = version is null ? null : probe.Get(url + "/api/tags");
        IReadOnlyList<string> models = ReadModels(tags);
        bool hasVision = tags is not null && OllamaVisionEngine.ModelListed(tags, vision);

        var items = new List<SetupItem>();
        if (local)
        {
            items.Add(program is not null
                ? new SetupItem("ollama", "Ollama", "Runs AI models on this computer.", SetupState.Ready, program)
                : new SetupItem("ollama", "Ollama", "Runs AI models on this computer.",
                    version is null ? SetupState.Missing : SetupState.Ready,
                    version is null ? "Not found." : "Answers, but the program was not found in the usual place.",
                    version is null ? "winget install -e --id Ollama.Ollama" : null,
                    "https://ollama.com/download/windows"));
        }

        items.Add(version is not null
            ? new SetupItem("ollama-server", "Ollama is running", $"Folio talks to it at {url}.", SetupState.Ready, $"Version {version}")
            : new SetupItem("ollama-server", "Ollama is running", $"Folio talks to it at {url}.",
                program is null && local ? SetupState.Missing : SetupState.Attention,
                program is null && local ? "Install Ollama first." : "No answer. Start Ollama from the Start menu, then check again.",
                program is not null && local ? "ollama serve" : null));

        if (version is not null)
        {
            items.Add(models.Count > 0
                ? new SetupItem("ollama-models", "Models", "Choose one under Edit → Settings → Models.", SetupState.Ready, string.Join(", ", models))
                : new SetupItem("ollama-models", "Models", "Choose one under Edit → Settings → Models.", SetupState.Attention,
                    "No models yet. Download one first.", "ollama pull qwen3:8b", "https://ollama.com/library"));
        }

        items.Add(hasVision
            ? new SetupItem("ollama-vision", $"Vision model for OCR ({vision})", "Reads short scans with layout and tables, and keeps the figures. Also needs Ghostscript.", SetupState.Ready, "Downloaded.")
            : new SetupItem("ollama-vision", $"Vision model for OCR ({vision})", "Reads short scans with layout and tables, and keeps the figures. Also needs Ghostscript.",
                SetupState.Missing,
                version is null ? "Can be checked when Ollama is running." : "Not downloaded.",
                version is not null && local && SafeModelName.IsMatch(vision) ? "ollama pull " + vision : null,
                "https://ollama.com/library"));

        if (local)
        {
            string? smi = probe.Find("nvidia-smi");
            string? gpu = smi is null ? null : probe.Run(smi, "--query-gpu=name,memory.total", "--format=csv,noheader");
            items.Add(gpu is not null
                ? new SetupItem("gpu", "Graphics card", "A model runs fast when it fits in graphics memory.", SetupState.Ready, gpu)
                : new SetupItem("gpu", "Graphics card", "A model runs fast when it fits in graphics memory.", SetupState.Missing,
                    "No NVIDIA card found. Ollama may still use an AMD card; otherwise models run on the processor, which is slower."));
        }

        string summary = version is null
            ? "Not running. Folio works without it; you only need it to keep AI work on this computer."
            : models.Count == 0 ? "Running, but there is no model yet." : models.Count == 1 ? "Running with 1 model." : $"Running with {models.Count} models.";
        return new SetupGroup("Local AI (Ollama)", summary, "ollama", items);
    }

    private static SetupGroup CheckDocuments(ISetupProbe probe)
    {
        string? pandoc = probe.Find("pandoc");
        string? latex = new[] { "pdflatex", "xelatex", "lualatex" }.Select(probe.Find).FirstOrDefault(p => p is not null);
        string? webView = probe.WebViewVersion();
        var items = new List<SetupItem>
        {
            Tool("pandoc", "Pandoc", "Needed for Convert / Export. Also gives better Word imports.", pandoc,
                pandoc is null ? null : probe.Run(pandoc, "--version"),
                "winget install -e --id JohnMacFarlane.Pandoc",
                "https://pandoc.org/installing.html"),
            latex is not null
                ? new SetupItem("latex", "MiKTeX (extra)", "Book-quality PDF export.", SetupState.Ready, latex)
                : new SetupItem("latex", "MiKTeX (extra)", "Book-quality PDF export. Without it Folio prints PDFs through Microsoft Edge.",
                    SetupState.Missing, "Not found. Folio works without it.",
                    "winget install -e --id MiKTeX.MiKTeX", PandocConverter.LatexWindowsDownloadUrl),
            webView is not null
                ? new SetupItem("webview2", "WebView2", "Shows the preview beside the editor.", SetupState.Ready, "Version " + webView)
                : new SetupItem("webview2", "WebView2", "Shows the preview beside the editor.", SetupState.Missing,
                    "Not found. The preview stays empty without it.",
                    "winget install -e --id Microsoft.EdgeWebView2Runtime",
                    "https://developer.microsoft.com/microsoft-edge/webview2/"),
        };

        string summary = webView is null
            ? "The preview needs WebView2."
            : pandoc is null ? "Reading and editing work. Export needs Pandoc." : "Ready.";
        return new SetupGroup("Word, export, and preview", summary, "importing", items);
    }

    private static SetupItem Tool(
        string id, string name, string purpose, string? path, string? version, string command, string url) =>
        path is not null
            ? new SetupItem(id, name, purpose, SetupState.Ready, Describe(version, path))
            : new SetupItem(id, name, purpose, SetupState.Missing, "Not found.", command, url);

    private static string Describe(string? version, string? path) =>
        string.IsNullOrWhiteSpace(version) ? path ?? string.Empty : $"{version} · {path}";

    private static string? ReadVersion(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? string.Empty);
            return doc.RootElement.GetProperty("version").GetString();
        }
        catch
        {
            return null;
        }
    }

    internal static IReadOnlyList<string> ReadModels(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? string.Empty);
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Select(m =>
                {
                    string name = m.GetProperty("name").GetString() ?? string.Empty;
                    double gb = m.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long bytes) ? bytes / 1e9 : 0;
                    return gb >= 0.1
                        ? name + " (" + gb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB)"
                        : name;
                })
                .Where(n => n.Length > 0)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Plain text for a support question. Holds program paths and versions, no keys or document text.</summary>
    public static string ToReport(IReadOnlyList<SetupGroup> groups)
    {
        var text = new StringBuilder($"Folio {AppInfo.Version}, {Environment.OSVersion.VersionString}\n");
        foreach (SetupGroup group in groups)
        {
            text.Append('\n').Append(group.Title).Append('\n');
            foreach (SetupItem item in group.Items)
            {
                text.Append($"- [{item.StateText}] {item.Name}: {item.Detail}\n");
            }
        }

        return text.ToString();
    }
}

public static class AppInfo
{
    /// <summary>For example 1.1.1, without the build hash.</summary>
    public static string Version =>
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "unknown";
}

internal sealed class SystemSetupProbe(AppSettings settings) : ISetupProbe
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public string? Find(string tool) => tool switch
    {
        "tesseract" => ToolLocator.FindTesseract(),
        "ghostscript" => OllamaVisionEngine.FindGhostscript(null),
        "ocrmypdf" => OcrmypdfEngine.FindExecutable(settings.OcrmypdfPath),
        "marker" => MarkerEngine.FindExecutable(settings.MarkerPath),
        "python" => FindPython(),
        "ollama" => ToolLocator.Find(null, string.Empty, "ollama") ?? Existing(LocalPrograms("Ollama", "ollama.exe")),
        "pandoc" => ToolLocator.Find(null, string.Empty, "pandoc"),
        _ => ToolLocator.Find(null, string.Empty, tool),
    };

    public string? Run(string exePath, params string[] arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments)
            {
                psi.ArgumentList.Add(argument);
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            // Old Tesseract versions print the version on the error stream.
            string text = output.GetAwaiter().GetResult();
            text = string.IsNullOrWhiteSpace(text) ? error.GetAwaiter().GetResult() : text;
            return process.ExitCode != 0
                ? null
                : text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        }
        catch
        {
            return null;
        }
    }

    public bool FileExists(string path) => File.Exists(path);

    public string? Get(string url)
    {
        try
        {
            using HttpResponseMessage response = Http.GetAsync(url).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode ? response.Content.ReadAsStringAsync().GetAwaiter().GetResult() : null;
        }
        catch
        {
            return null;
        }
    }

    public string? WebViewVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch
        {
            return null;
        }
    }

    private static string? FindPython()
    {
        // Windows ships a python.exe in WindowsApps that only opens the Store; it does not answer --version.
        string? found = ToolLocator.Find(null, string.Empty, "python");
        if (found is not null && !found.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            return found;
        }

        try
        {
            string root = LocalPrograms("Python");
            string? installed = Directory.Exists(root)
                ? Directory.GetDirectories(root, "Python3*")
                    .OrderByDescending(d => d.Length).ThenByDescending(d => d, StringComparer.Ordinal)
                    .Select(d => Path.Combine(d, "python.exe"))
                    .FirstOrDefault(File.Exists)
                : null;
            return installed ?? found;
        }
        catch
        {
            return found;
        }
    }

    private static string LocalPrograms(params string[] parts) =>
        Path.Combine(new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs",
        }.Concat(parts).ToArray());

    private static string? Existing(string path) => File.Exists(path) ? path : null;
}

/// <summary>Opens links and runs a setup command in a visible PowerShell window, after the user asked for it.</summary>
internal static class SetupActions
{
    public static void OpenLink(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    public static void RunInPowerShell(string command)
    {
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false };
        foreach (string argument in new[]
                 {
                     "-NoLogo", "-NoExit", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Encode(command),
                 })
        {
            psi.ArgumentList.Add(argument);
        }

        Process.Start(psi)?.Dispose();
    }

    /// <summary>Shows the command first, so the window explains itself.</summary>
    internal static string Encode(string command)
    {
        string script =
            "Write-Host @'\n" + command + "\n'@ -ForegroundColor Cyan\n" + command +
            "\nWrite-Host ''\nWrite-Host 'Finished. Close this window and choose Check again in Folio.' -ForegroundColor Green";
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }
}
