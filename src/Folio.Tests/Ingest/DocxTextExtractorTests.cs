using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class DocxTextExtractorTests
{
    [Fact]
    public void ExtractWithOpenXml_ReturnsText_FromDocx()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            const string expected = "Hello DOCX paragraph for Folio ingest tests.";
            string path = FixtureFactory.CreateDocx(dir, "sample.docx", expected);

            string extracted = DocxTextExtractor.ExtractWithOpenXml(path);

            Assert.Contains("Hello DOCX", extracted, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(extracted));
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
