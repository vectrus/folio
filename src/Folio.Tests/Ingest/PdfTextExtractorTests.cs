using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class PdfTextExtractorTests
{
    [Fact]
    public void Extract_ReturnsText_FromTextLayerPdf()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            const string expected = "Hello PDF text layer content for Folio import tests!";
            string path = FixtureFactory.CreateTextPdf(dir, "text-layer.pdf", expected);

            string extracted = PdfTextExtractor.Extract(path);

            Assert.Contains("Hello PDF", extracted, StringComparison.Ordinal);
            Assert.True(PdfTextExtractor.CountNonWhitespace(extracted) >= DocumentCapabilityGate.MinimumPdfNonWhitespaceChars);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public void Extract_ReturnsNearEmpty_FromEmptyTextPdf()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string path = FixtureFactory.CreateEmptyTextPdf(dir, "empty-text.pdf");

            string extracted = PdfTextExtractor.Extract(path);

            Assert.True(PdfTextExtractor.CountNonWhitespace(extracted) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    private static void TryDeleteDirectory(string dir)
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
            // Best effort.
        }
    }
}
