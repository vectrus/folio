using Folio.App;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class OcrPlannerTests
{
    private static PdfProfile Scan(int pages = 5, double? dpi = 300, int rotated = 0, int landscape = 0, int text = 0) =>
        new(pages, Math.Min(pages, 12), text, pages, dpi, rotated, landscape);

    private static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---- Profiler ----

    [Fact]
    public void Profiler_MeasuresImageDpi_ForScan()
    {
        string dir = NewDir();
        try
        {
            string pdf = FixtureFactory.CreateImagePdf(dir, "scan.pdf", widthPx: 1700); // 200 dpi on 8.5in
            PdfProfile profile = PdfProfiler.Analyze(pdf);

            Assert.Equal(1, profile.PageCount);
            Assert.Equal(0, profile.PagesWithText);
            Assert.Equal(1, profile.PagesWithImages);
            Assert.NotNull(profile.MedianImageDpi);
            Assert.InRange(profile.MedianImageDpi!.Value, 195, 205);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Profiler_SeesTextPages_AndRotation()
    {
        string dir = NewDir();
        try
        {
            PdfProfile text = PdfProfiler.Analyze(
                FixtureFactory.CreateTextPdf(dir, "t.pdf", "A real text layer with plenty of characters."));
            Assert.Equal(1, text.PagesWithText);

            PdfProfile rotated = PdfProfiler.Analyze(
                FixtureFactory.CreateImagePdf(dir, "r.pdf", 850, rotate: 90));
            Assert.Equal(1, rotated.RotatedPages);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Profiler_ReturnsUnknown_ForGarbage()
    {
        string dir = NewDir();
        try
        {
            string path = Path.Combine(dir, "bad.pdf");
            File.WriteAllText(path, "not a pdf");
            Assert.Equal(PdfProfile.Unknown, PdfProfiler.Analyze(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- Settings choice ----

    [Fact]
    public void LowDpi_Resamples_HighDpi_DoesNot()
    {
        OcrPlan low = OcrPlanner.Plan(Scan(dpi: 150), "auto", markerAvailable: false, gpuAvailable: false);
        OcrPlan high = OcrPlanner.Plan(Scan(dpi: 400), "auto", markerAvailable: false, gpuAvailable: false);
        OcrPlan unknown = OcrPlanner.Plan(Scan(dpi: null), "auto", markerAvailable: false, gpuAvailable: false);

        Assert.Equal(300, low.Ocrmypdf.Oversample);
        Assert.Equal(0, high.Ocrmypdf.Oversample);
        Assert.Equal(300, unknown.Ocrmypdf.Oversample);
    }

    [Fact]
    public void BigCleanScan_SkipsDeskew_SmallOrBlurryDoesNot()
    {
        Assert.False(OcrPlanner.Plan(Scan(pages: 300, dpi: 400), "auto", false, false).Ocrmypdf.Deskew);
        Assert.True(OcrPlanner.Plan(Scan(pages: 300, dpi: 150), "auto", false, false).Ocrmypdf.Deskew);
        Assert.True(OcrPlanner.Plan(Scan(pages: 10, dpi: 400), "auto", false, false).Ocrmypdf.Deskew);
    }

    // ---- Engine choice ----

    [Fact]
    public void Auto_WithoutMarker_UsesOcrmypdf()
    {
        OcrPlan plan = OcrPlanner.Plan(Scan(), "auto", markerAvailable: false, gpuAvailable: true);
        Assert.Equal("ocrmypdf", plan.PreferredEngine);
        Assert.Contains("Marker is not installed", plan.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Auto_ShortDocWithMarker_UsesMarker()
    {
        OcrPlan plan = OcrPlanner.Plan(Scan(pages: 10), "auto", markerAvailable: true, gpuAvailable: false);
        Assert.Equal("marker", plan.PreferredEngine);
    }

    [Fact]
    public void Auto_LongDocOnCpu_UsesOcrmypdf_ButGpuAllowsMarker()
    {
        PdfProfile book = Scan(pages: OcrPlanner.MarkerCpuPageLimit + 1);
        Assert.Equal("ocrmypdf", OcrPlanner.Plan(book, "auto", true, gpuAvailable: false).PreferredEngine);
        Assert.Equal("marker", OcrPlanner.Plan(book, "auto", true, gpuAvailable: true).PreferredEngine);
    }

    [Fact]
    public void LowDpiScan_MentionsWhyMarker()
    {
        OcrPlan plan = OcrPlanner.Plan(Scan(dpi: 120), "auto", markerAvailable: true, gpuAvailable: false);
        Assert.Equal("marker", plan.PreferredEngine);
        Assert.Contains("low-resolution", plan.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplicitSettings_AreRespected()
    {
        PdfProfile book = Scan(pages: 500);
        Assert.Equal("ocrmypdf", OcrPlanner.Plan(Scan(), "ocrmypdf", true, true).PreferredEngine);
        Assert.Equal("marker", OcrPlanner.Plan(book, "marker", true, false).PreferredEngine);
        // Asked for Marker but it is not installed: still works via OCRmyPDF.
        Assert.Equal("ocrmypdf", OcrPlanner.Plan(Scan(), "marker", false, false).PreferredEngine);
    }

    [Theory]
    [InlineData(null, "auto")]
    [InlineData("", "auto")]
    [InlineData("nonsense", "auto")]
    [InlineData("Marker", "marker")]
    [InlineData(" OCRmyPDF ", "ocrmypdf")]
    public void EngineSetting_IsNormalized(string? input, string expected) =>
        Assert.Equal(expected, OcrEngineFactory.Normalize(input));

    [Fact]
    public void MixedDocument_IsNoted()
    {
        OcrPlan plan = OcrPlanner.Plan(Scan(text: 2), "auto", false, false);
        Assert.Contains("Mixed document", plan.Summary, StringComparison.Ordinal);
    }

    // ---- Arguments ----

    [Fact]
    public void OcrmypdfArguments_FollowOptions()
    {
        var off = OcrmypdfEngine.BuildArguments("eng", "in.pdf", "out.pdf", new OcrmypdfOptions(0, false, false));
        Assert.DoesNotContain("--deskew", off);
        Assert.DoesNotContain("--rotate-pages", off);
        Assert.DoesNotContain("--oversample", off);
        Assert.Contains("--skip-text", off);

        var on = OcrmypdfEngine.BuildArguments("eng", "in.pdf", "out.pdf", new OcrmypdfOptions(300, true, true));
        Assert.Contains("--deskew", on);
        Assert.Equal("300", on[on.ToList().IndexOf("--oversample") + 1]);
    }

    // ---- Marker ----

    [Fact]
    public void Marker_CleanMarkdown_DropsImageLinksOnly()
    {
        string cleaned = MarkerEngine.CleanMarkdown(
            "# Title\n\n![](_page_0_Figure_1.jpeg)\n\nText with [a link](https://x.test) kept.\n![alt](img.png)\n");

        Assert.DoesNotContain("![", cleaned, StringComparison.Ordinal);
        Assert.Contains("# Title", cleaned, StringComparison.Ordinal);
        Assert.Contains("[a link](https://x.test)", cleaned, StringComparison.Ordinal);
    }

    [Fact]
    public void Marker_FindsMarkdownOutput_InSubfolder()
    {
        string dir = NewDir();
        try
        {
            string sub = Path.Combine(dir, "doc");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "doc.md"), "# Hi");
            File.WriteAllText(Path.Combine(sub, "doc_meta.json"), "{}");

            Assert.Equal(Path.Combine(sub, "doc.md"), MarkerEngine.FindMarkdownOutput(dir));
            Assert.Null(MarkerEngine.FindMarkdownOutput(Path.Combine(dir, "missing")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- Fallback ----

    private sealed class Fake(string name, bool available, OcrOutcome outcome) : IPdfOcrEngine
    {
        public int Calls { get; private set; }

        public bool IsAvailable => available;

        public string Name => name;

        public Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(outcome);
        }
    }

    [Fact]
    public async Task Fallback_UsesSecond_WhenFirstFails()
    {
        var first = new Fake("Marker", true, new OcrOutcome(false, null, "models missing"));
        var second = new Fake("OCRmyPDF", true, new OcrOutcome(true, "x.pdf", null));

        OcrOutcome result = await new FallbackOcrEngine(first, second).OcrAsync("in.pdf");

        Assert.True(result.Success);
        Assert.Equal("OCRmyPDF", result.EngineName);
        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
    }

    [Fact]
    public async Task Fallback_SkipsUnavailableFirst_AndReportsBothErrors()
    {
        var missing = new Fake("Marker", false, new OcrOutcome(false, null, "n/a"));
        var failing = new Fake("OCRmyPDF", true, new OcrOutcome(false, null, "gs missing"));
        var engine = new FallbackOcrEngine(missing, failing);

        OcrOutcome result = await engine.OcrAsync("in.pdf");

        Assert.False(result.Success);
        Assert.Equal(0, missing.Calls);
        Assert.Contains("gs missing", result.Error, StringComparison.Ordinal);

        var firstFails = new FallbackOcrEngine(
            new Fake("Marker", true, new OcrOutcome(false, null, "boom")), failing);
        OcrOutcome both = await firstFails.OcrAsync("in.pdf");
        Assert.Contains("Marker: boom", both.Error, StringComparison.Ordinal);
        Assert.Contains("gs missing", both.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ingest_UsesMarkerMarkdown_AndRecordsEngine()
    {
        string dir = NewDir();
        try
        {
            string scan = FixtureFactory.CreateEmptyTextPdf(dir, "scan.pdf");
            string work = Path.Combine(dir, "marker-work");
            Directory.CreateDirectory(work);
            string md = Path.Combine(work, "scan.md");
            File.WriteAllText(
                md,
                "# Heading\n\n![](_page_0_Figure_0.jpeg)\n\nRecognised paragraph with enough characters to pass the gate.\n");
            var engine = new Fake("Marker (Surya)", true, new OcrOutcome(true, null, null, md, work, "Marker (Surya)"));

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(scan, engine);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Contains("Marker (Surya)", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("# Heading", result.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("![", result.Markdown, StringComparison.Ordinal);
            Assert.False(Directory.Exists(work), "work folder should be cleaned up");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
