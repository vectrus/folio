using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class DocumentCapabilityGateTests
{
    [Fact]
    public async Task CheckAsync_Fails_ForEmptyTextPdf_WithOcrMessage()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string path = FixtureFactory.CreateEmptyTextPdf(dir, "image-only.pdf");

            CapabilityCheckResult result = await DocumentCapabilityGate.CheckAsync(path);

            Assert.False(result.Capable);
            Assert.Equal(SourceKind.Pdf, result.SourceKind);
            Assert.Contains("no usable text layer", result.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("OCR is not available", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task IngestAsync_Fails_ForEmptyTextPdf_WithOcrMessage()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string path = FixtureFactory.CreateEmptyTextPdf(dir, "image-only.pdf");

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(path);

            Assert.False(result.Success);
            Assert.Equal(SourceKind.Pdf, result.SourceKind);
            Assert.Contains("OCR is not available", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("text layer", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task IngestAsync_Succeeds_ForTextLayerPdf()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string path = FixtureFactory.CreateTextPdf(
                dir,
                "report.pdf",
                "Enough non-whitespace characters for the PDF capability gate threshold!");

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(path);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(SourceKind.Pdf, result.SourceKind);
            Assert.Equal("report.pdf", result.SourceFileName);
            Assert.Contains("Enough non-whitespace", result.Markdown ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task IngestAsync_Succeeds_ForDocx()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string path = FixtureFactory.CreateDocx(dir, "notes.docx", "Imported Word body text for Folio.");

            DocumentIngestResult result = await DocumentIngestService.IngestAsync(path);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(SourceKind.Docx, result.SourceKind);
            Assert.Contains("Imported Word body", result.Markdown ?? string.Empty, StringComparison.Ordinal);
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
