using System.Text;
using Folio.App;
using Folio.App.Help;
using Folio.App.Ingest;

namespace Folio.Tests.Help;

public class SetupCheckTests
{
    [Fact]
    public void EmptyComputer_ShowsEverythingAsMissing_WithAWayToGetIt()
    {
        IReadOnlyList<SetupGroup> groups = SetupCheck.Run(new AppSettings(), new FakeProbe());

        foreach (string id in new[] { "tesseract", "ghostscript", "python", "ollama", "pandoc", "latex", "webview2" })
        {
            SetupItem item = Item(groups, id);
            Assert.Equal(SetupState.Missing, item.State);
            Assert.NotNull(item.Command);
            Assert.StartsWith("https://", item.DownloadUrl, StringComparison.Ordinal);
        }

        // pip cannot run before Python is there.
        Assert.Null(Item(groups, "ocrmypdf").Command);
        Assert.Contains("Python first", Item(groups, "ocrmypdf").Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CompleteComputer_ShowsVersionsAndPaths()
    {
        var probe = FakeProbe.Complete();
        var settings = new AppSettings { OcrTessdataPath = @"C:\best" };
        IReadOnlyList<SetupGroup> groups = SetupCheck.Run(settings, probe);

        Assert.All(
            groups.SelectMany(g => g.Items),
            i => Assert.True(i.State == SetupState.Ready, $"{i.Id}: {i.Detail}"));
        Assert.Contains("tesseract version", Item(groups, "tesseract").Detail, StringComparison.Ordinal);
        Assert.Contains(@"C:\tools\tesseract.exe", Item(groups, "tesseract").Detail, StringComparison.Ordinal);
        Assert.Contains("qwen2.5vl:7b (6.0 GB)", Item(groups, "ollama-models").Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void StorePythonStub_IsNotPython()
    {
        var probe = new FakeProbe();
        probe.Tools["python"] = @"C:\Users\me\AppData\Local\Microsoft\WindowsApps\python.exe";
        probe.DoesNotRun.Add("python");
        Assert.Equal(SetupState.Missing, Item(SetupCheck.Run(new AppSettings(), probe), "python").State);
    }

    [Fact]
    public void MissingLanguageFile_NeedsAttention_AndNamesTheLanguage()
    {
        var probe = FakeProbe.Complete();
        var settings = new AppSettings { OcrTessdataPath = @"C:\best", OcrLanguages = "nld+deu" };
        SetupItem item = Item(SetupCheck.Run(settings, probe), "languages");
        Assert.Equal(SetupState.Attention, item.State);
        Assert.Contains("Missing: deu", item.Detail, StringComparison.Ordinal);
        Assert.Contains("-Languages nld,deu", item.Command, StringComparison.Ordinal);
    }

    [Fact]
    public void OllamaInstalledButNotRunning_NeedsAttention()
    {
        var probe = FakeProbe.Complete();
        probe.Pages.Clear();
        IReadOnlyList<SetupGroup> groups = SetupCheck.Run(new AppSettings(), probe);
        Assert.Equal(SetupState.Ready, Item(groups, "ollama").State);
        Assert.Equal(SetupState.Attention, Item(groups, "ollama-server").State);
        Assert.Null(Item(groups, "ollama-vision").Command);
    }

    [Fact]
    public void ModelNameFromSettings_CannotAddACommand()
    {
        var probe = FakeProbe.Complete();
        var settings = new AppSettings { OllamaVisionModel = "x; Remove-Item C:\\" };
        Assert.Null(Item(SetupCheck.Run(settings, probe), "ollama-vision").Command);
    }

    [Fact]
    public void OllamaOnAnotherComputer_DoesNotOfferToInstallItHere()
    {
        var settings = new AppSettings { OllamaUrl = "https://ai.example.org" };
        IReadOnlyList<SetupGroup> groups = SetupCheck.Run(settings, new FakeProbe());
        Assert.DoesNotContain(groups.SelectMany(g => g.Items), i => i.Id is "ollama" or "gpu");
    }

    [Fact]
    public void Report_HoldsNoKeys()
    {
        var settings = new AppSettings();
        string report = SetupCheck.ToReport(SetupCheck.Run(settings, FakeProbe.Complete()));
        Assert.Contains("[Installed] Tesseract", report, StringComparison.Ordinal);
        Assert.DoesNotContain("key", report, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PowerShellWindow_ReceivesTheExactCommand()
    {
        string script = Encoding.Unicode.GetString(Convert.FromBase64String(SetupActions.Encode(SetupCheck.GhostscriptCommand)));
        Assert.Contains("\n" + SetupCheck.GhostscriptCommand + "\n", script, StringComparison.Ordinal);
    }

    [Fact]
    public void AppendToPath_AddsOnlyNewFolders()
    {
        Assert.Equal(
            @"C:\Windows;C:\Tools\;C:\gs\bin",
            ToolLocator.AppendToPath(@"C:\Windows;C:\Tools\", [@"c:\tools", null, " ", @"C:\gs\bin", @"C:\gs\bin\"]));
    }

    [Fact]
    public void CheckScript_ShipsWithFolio()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "setup", "check-ocr.ps1")));
    }

    private static SetupItem Item(IReadOnlyList<SetupGroup> groups, string id) =>
        groups.SelectMany(g => g.Items).Single(i => i.Id == id);

    internal sealed class FakeProbe : ISetupProbe
    {
        public Dictionary<string, string> Tools { get; } = new();
        public HashSet<string> DoesNotRun { get; } = new();
        public Dictionary<string, string> Pages { get; } = new();
        public string? WebView { get; set; }

        public static FakeProbe Complete()
        {
            var probe = new FakeProbe { WebView = "143.0" };
            foreach (string tool in new[]
                     {
                         "tesseract", "ghostscript", "python", "ocrmypdf", "marker", "ollama", "pandoc", "pdflatex", "nvidia-smi",
                     })
            {
                probe.Tools[tool] = $@"C:\tools\{tool}.exe";
            }

            probe.Pages["http://localhost:11434/api/version"] = """{"version":"0.40.25"}""";
            probe.Pages["http://localhost:11434/api/tags"] = """{"models":[{"name":"qwen2.5vl:7b","size":6000000000}]}""";
            return probe;
        }

        public string? Find(string tool) => Tools.GetValueOrDefault(tool);

        public string? Run(string exePath, params string[] arguments)
        {
            string tool = Path.GetFileNameWithoutExtension(exePath);
            return DoesNotRun.Contains(tool) ? null : tool + " version 1.0";
        }

        public bool FileExists(string path) =>
            path.EndsWith("check-ocr.ps1", StringComparison.Ordinal) ||
            Path.GetFileName(path) is "nld.traineddata" or "eng.traineddata" or "osd.traineddata";

        public string? Get(string url) => Pages.GetValueOrDefault(url);

        public string? WebViewVersion() => WebView;
    }
}
