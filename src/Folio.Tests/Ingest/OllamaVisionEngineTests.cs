using System.Net;
using System.Net.Http;
using System.Text;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class OllamaVisionEngineTests
{
    private sealed class FakeOllama(string tagsJson, Func<string, string> chat) : HttpMessageHandler
    {
        public int ChatCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/api/tags")
            {
                return Json(tagsJson);
            }

            ChatCalls++;
            string body = await request.Content!.ReadAsStringAsync(ct);
            return Json(chat(body));
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private const string Tags = """{"models":[{"name":"qwen2.5vl:7b"},{"name":"gemma4:latest"}]}""";

    private static string Reply(string text) =>
        System.Text.Json.JsonSerializer.Serialize(new { message = new { role = "assistant", content = text } });

    private static OllamaVisionEngine.PageRenderer TwoPages() => (_, dir, _) =>
    {
        var files = new List<string>();
        for (int i = 1; i <= 2; i++)
        {
            string p = Path.Combine(dir, $"page-{i:D4}.png");
            File.WriteAllBytes(p, new byte[] { 1, 2, 3 });
            files.Add(p);
        }

        return Task.FromResult<IReadOnlyList<string>>(files);
    };

    [Theory]
    [InlineData("qwen2.5vl:7b", true)]
    [InlineData("gemma4", true)] // bare name matches :latest
    [InlineData("qwen2.5vl:3b", false)]
    [InlineData("llava", false)]
    public void ModelListed_MatchesNames(string model, bool expected) =>
        Assert.Equal(expected, OllamaVisionEngine.ModelListed(Tags, model));

    [Fact]
    public void ModelListed_IsFalse_ForGarbage()
    {
        Assert.False(OllamaVisionEngine.ModelListed("<html>", "qwen2.5vl:7b"));
        Assert.False(OllamaVisionEngine.ModelListed("{}", "qwen2.5vl:7b"));
    }

    [Fact]
    public void StripFence_RemovesMarkdownFence_ButKeepsPlainText()
    {
        Assert.Equal("# Title\n\nBody", OllamaVisionEngine.StripFence("```markdown\n# Title\n\nBody\n```"));
        Assert.Equal("plain text", OllamaVisionEngine.StripFence("  plain text \n"));
        Assert.Equal("a\n```\ncode\n```\nb", OllamaVisionEngine.StripFence("a\n```\ncode\n```\nb"));
    }

    [Fact]
    public void ParseChatContent_ReadsContent_AndSurfacesErrors()
    {
        Assert.Equal("hello", OllamaVisionEngine.ParseChatContent(Reply("hello")));
        var ex = Assert.Throws<InvalidOperationException>(
            () => OllamaVisionEngine.ParseChatContent("""{"error":"model requires more memory"}"""));
        Assert.Contains("more memory", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ChatBody_CarriesModelImageAndDeterministicOptions()
    {
        string body = OllamaVisionEngine.BuildChatBody("qwen2.5vl:7b", "QUJD");
        Assert.Contains("\"model\":\"qwen2.5vl:7b\"", body, StringComparison.Ordinal);
        Assert.Contains("\"images\":[\"QUJD\"]", body, StringComparison.Ordinal);
        Assert.Contains("\"temperature\":0", body, StringComparison.Ordinal);
        Assert.Contains("\"stream\":false", body, StringComparison.Ordinal);
    }

    [Fact]
    public void NotAvailable_WhenModelMissing_OrServerDown()
    {
        var missing = new OllamaVisionEngine(null, "other-model:1b", null, new FakeOllama(Tags, _ => Reply("x")), TwoPages());
        Assert.False(missing.IsAvailable);

        var down = new OllamaVisionEngine(
            "http://127.0.0.1:1",
            "qwen2.5vl:7b",
            null,
            renderer: TwoPages());
        Assert.False(down.IsAvailable);
    }

    [Fact]
    public async Task Ocr_JoinsPages_AndStripsFences()
    {
        int n = 0;
        var handler = new FakeOllama(Tags, _ => Reply(++n == 1 ? "```markdown\n# One\n```" : "Page two"));
        var engine = new OllamaVisionEngine(null, "qwen2.5vl:7b", null, handler, TwoPages());
        Assert.True(engine.IsAvailable);

        OcrOutcome outcome = await engine.OcrAsync("scan.pdf");
        try
        {
            Assert.True(outcome.Success, outcome.Error);
            Assert.Equal(2, handler.ChatCalls);
            Assert.Equal("# One\n\nPage two", File.ReadAllText(outcome.OutputMarkdownPath!));
            Assert.Contains("qwen2.5vl:7b", outcome.EngineName, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(outcome.WorkDirectory!, recursive: true);
        }
    }

    private sealed class Collector : IProgress<ImportProgress>
    {
        public List<ImportProgress> Items { get; } = new();

        public void Report(ImportProgress value) => Items.Add(value);
    }

    [Fact]
    public async Task Ocr_ReportsPageProgress()
    {
        var handler = new FakeOllama(Tags, _ => Reply("text"));
        var seen = new Collector();
        var engine = new OllamaVisionEngine(null, "qwen2.5vl:7b", null, handler, TwoPages()) { Progress = seen };

        OcrOutcome outcome = await engine.OcrAsync("scan.pdf");
        Directory.Delete(outcome.WorkDirectory!, recursive: true);

        Assert.Contains(seen.Items, p => p.Message.Contains("Reading page 1 of 2", StringComparison.Ordinal) && p.Fraction == 0);
        Assert.Contains(seen.Items, p => p.Message.Contains("Reading page 2 of 2", StringComparison.Ordinal) && p.Fraction == 0.5);
        Assert.Equal(1.0, seen.Items[^1].Fraction);
    }

    [Fact]
    public void RemainingTime_IsEmptyUntilAPageIsDone_ThenEstimates()
    {
        Assert.Equal(string.Empty, ProgressText.Remaining(TimeSpan.FromMinutes(1), 0, 10));
        Assert.Contains("about 9 min left", ProgressText.Remaining(TimeSpan.FromMinutes(1), 1, 10), StringComparison.Ordinal);
        Assert.Contains("under 2 min", ProgressText.Remaining(TimeSpan.FromSeconds(30), 9, 10), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ocr_Fails_WithPageNumber_WhenOllamaErrors()
    {
        var handler = new FakeOllama(Tags, _ => """{"error":"out of memory"}""");
        var engine = new OllamaVisionEngine(null, "qwen2.5vl:7b", null, handler, TwoPages());

        OcrOutcome outcome = await engine.OcrAsync("scan.pdf");

        Assert.False(outcome.Success);
        Assert.Contains("Page 1 of 2", outcome.Error, StringComparison.Ordinal);
        Assert.Contains("out of memory", outcome.Error, StringComparison.Ordinal);
    }

    // ---- Planner ----

    private static PdfProfile Scan(int pages) => new(pages, Math.Min(pages, 12), 0, pages, 300, 0, 0);

    [Fact]
    public void Auto_PrefersOllama_ForShortDocs_WhenAvailable()
    {
        OcrPlan plan = OcrPlanner.Plan(Scan(10), "auto", markerAvailable: true, gpuAvailable: true, ollamaAvailable: true);
        Assert.Equal("ollama", plan.PreferredEngine);
    }

    [Fact]
    public void Auto_SkipsOllama_ForLongDocs()
    {
        OcrPlan plan = OcrPlanner.Plan(
            Scan(OcrPlanner.OllamaPageLimit + 1), "auto", markerAvailable: false, gpuAvailable: true, ollamaAvailable: true);
        Assert.Equal("ocrmypdf", plan.PreferredEngine);
    }

    [Fact]
    public void ExplicitOllama_IsUsedForLongDocs_AndIgnoredWhenUnavailable()
    {
        Assert.Equal("ollama", OcrPlanner.Plan(Scan(200), "ollama", false, false, ollamaAvailable: true).PreferredEngine);

        OcrPlan unavailable = OcrPlanner.Plan(Scan(5), "ollama", false, false, ollamaAvailable: false);
        Assert.Equal("ocrmypdf", unavailable.PreferredEngine);
        Assert.Contains("Ollama vision model is not available", unavailable.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrmypdfSetting_NeverUsesOllama() =>
        Assert.Equal("ocrmypdf", OcrPlanner.Plan(Scan(5), "ocrmypdf", true, true, ollamaAvailable: true).PreferredEngine);

    [Fact]
    public void EngineSetting_AcceptsOllama() =>
        Assert.Equal("ollama", OcrEngineFactory.Normalize(" Ollama "));

    // ---- Live (opt-in): FOLIO_LIVE_OLLAMA=C:\path\scan.pdf with Ollama running ----

    [Fact]
    public async Task Live_RecognisesRealScan_WhenEnabled()
    {
        string? pdf = Environment.GetEnvironmentVariable("FOLIO_LIVE_OLLAMA");
        if (string.IsNullOrWhiteSpace(pdf) || !File.Exists(pdf))
        {
            return;
        }

        var engine = new OllamaVisionEngine();
        Assert.True(engine.IsAvailable, "Ollama, the model, or Ghostscript is missing.");

        OcrOutcome outcome = await engine.OcrAsync(pdf);
        Assert.True(outcome.Success, outcome.Error);
        File.WriteAllText(
            Path.Combine(Path.GetTempPath(), "folio-live-ollama.md"),
            File.ReadAllText(outcome.OutputMarkdownPath!));
        if (outcome.ImagesDirectory is not null)
        {
            string target = Path.Combine(Path.GetTempPath(), "folio-live-images");
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(outcome.ImagesDirectory))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }
        }

        Directory.Delete(outcome.WorkDirectory!, recursive: true);
    }
}
