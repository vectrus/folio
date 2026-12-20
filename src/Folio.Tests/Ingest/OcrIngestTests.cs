using System.Runtime.CompilerServices;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

internal static class OcrTestSetup
{
    // Tests must not depend on whether OCRmyPDF happens to be installed on the machine.
    [ModuleInitializer]
    internal static void DisableRealOcr() => DocumentIngestService.OcrEngineOverride = new NoOcrEngine();
}

public class OcrIngestTests
{
    private sealed class FakeOcr(Func<string, OcrOutcome> run) : IPdfOcrEngine
    {
        public bool IsAvailable => true;

        public string Name => "FakeOCR";

        public int Calls { get; private set; }

        public Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(run(pdfPath));
        }
    }

    private static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task ImageOnlyPdf_IsOcrd_WhenEngineAvailable()
    {
        string dir = NewDir();
        try
        {
            string scan = FixtureFactory.CreateEmptyTextPdf(dir, "scan.pdf");
            var ocr = new FakeOcr(_ =>
            {
                string outDir = Path.Combine(dir, "ocr-out");
                Directory.CreateDirectory(outDir);
                string pdf = FixtureFactory.CreateTextPdf(
                    outDir, "ocr.pdf", "Recognised text that is long enough to pass the capability gate.");
                return new OcrOutcome(true, pdf, null);
            });

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(scan, ocr);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(1, ocr.Calls);
            Assert.Contains("Recognised text", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("OCR", result.Markdown, StringComparison.Ordinal);
            Assert.Equal("scan.pdf", result.SourceFileName);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ImageOnlyPdf_ReportsOcrFailure()
    {
        string dir = NewDir();
        try
        {
            string scan = FixtureFactory.CreateEmptyTextPdf(dir, "scan.pdf");
            var ocr = new FakeOcr(_ => new OcrOutcome(false, null, "Ghostscript may be missing."));

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(scan, ocr);

            Assert.False(result.Success);
            Assert.Contains("OCR did not succeed", result.ErrorMessage, StringComparison.Ordinal);
            Assert.Contains("Ghostscript", result.ErrorMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ImageOnlyPdf_WithoutEngine_KeepsFriendlyRefusal()
    {
        string dir = NewDir();
        try
        {
            string scan = FixtureFactory.CreateEmptyTextPdf(dir, "scan.pdf");

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(scan, new NoOcrEngine());

            Assert.False(result.Success);
            Assert.Contains("OCR is not available", result.ErrorMessage, StringComparison.Ordinal);
            Assert.Contains("OCR-SETUP.md", result.ErrorMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task TextPdf_NeverCallsOcr()
    {
        string dir = NewDir();
        try
        {
            string pdf = FixtureFactory.CreateTextPdf(
                dir, "text.pdf", "Plenty of real text in this PDF so that OCR is never needed.");
            var ocr = new FakeOcr(_ => new OcrOutcome(false, null, "should not run"));

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(pdf, ocr);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(0, ocr.Calls);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(null, "nld+eng")]
    [InlineData("", "nld+eng")]
    [InlineData("eng", "eng")]
    [InlineData("deu+fra", "deu+fra")]
    [InlineData("eng; rm -rf /", "nld+eng")]
    [InlineData("eng --evil", "nld+eng")]
    public void Languages_AreSanitized(string? input, string expected) =>
        Assert.Equal(expected, OcrmypdfEngine.SanitizeLanguages(input));

    [Fact]
    public void Arguments_UseQualitySettings()
    {
        var args = OcrmypdfEngine.BuildArguments("nld+eng", "in.pdf", "out.pdf");

        Assert.Contains("--deskew", args);
        Assert.Contains("--skip-text", args);
        Assert.Contains("--rotate-pages", args);
        Assert.Equal("300", args[args.ToList().IndexOf("--oversample") + 1]);
        Assert.Equal("in.pdf", args[^2]);
        Assert.Equal("out.pdf", args[^1]);
    }

    [Fact]
    public void FindExecutable_UsesConfiguredPath()
    {
        string dir = NewDir();
        try
        {
            string exe = Path.Combine(dir, "ocrmypdf.exe");
            File.WriteAllText(exe, "x");
            Assert.Equal(exe, OcrmypdfEngine.FindExecutable(exe));
            Assert.True(new OcrmypdfEngine(exe).IsAvailable);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
