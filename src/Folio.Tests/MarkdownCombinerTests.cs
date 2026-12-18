using Folio.App;

namespace Folio.Tests;

public class MarkdownCombinerTests
{
    [Fact]
    public async Task CombineAsync_IncludesMdAndDocx_Sections()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string mdPath = Path.Combine(dir, "alpha.md");
            await File.WriteAllTextAsync(mdPath, "Markdown body from alpha.");

            string docxPath = FixtureFactory.CreateDocx(dir, "bravo.docx", "Word body from bravo.");

            CombineResult result = await MarkdownCombiner.CombineAsync([mdPath, docxPath]);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.NotNull(result.Markdown);
            Assert.Contains("# alpha", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("Markdown body from alpha.", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("# bravo", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("Word body from bravo.", result.Markdown, StringComparison.Ordinal);
            Assert.Empty(result.Skipped);
            Assert.Equal(2, result.IncludedFileNames.Count);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CombineAsync_IncludesMdAndTextPdf_Sections()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string mdPath = Path.Combine(dir, "notes.md");
            await File.WriteAllTextAsync(mdPath, "Notes markdown section.");

            string pdfPath = FixtureFactory.CreateTextPdf(
                dir,
                "report.pdf",
                "Enough non-whitespace PDF text for combine capability gate!!");

            CombineResult result = await MarkdownCombiner.CombineAsync([mdPath, pdfPath]);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Contains("# notes", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Notes markdown section.", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("# report", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Enough non-whitespace PDF", result.Markdown!, StringComparison.Ordinal);
            Assert.Empty(result.Skipped);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CombineAsync_SkipsEmptyPdf_KeepsOtherFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string mdPath = Path.Combine(dir, "keep.md");
            await File.WriteAllTextAsync(mdPath, "Keep this markdown section.");

            string emptyPdf = FixtureFactory.CreateEmptyTextPdf(dir, "image-only.pdf");
            string docxPath = FixtureFactory.CreateDocx(dir, "also.docx", "Also keep this Word text.");

            CombineResult result = await MarkdownCombiner.CombineAsync([mdPath, emptyPdf, docxPath]);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Single(result.Skipped);
            Assert.Equal("image-only.pdf", result.Skipped[0].FileName);
            Assert.Contains("OCR is not available", result.Skipped[0].Reason, StringComparison.OrdinalIgnoreCase);

            Assert.Contains("# keep", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Keep this markdown section.", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("# also", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Also keep this Word text.", result.Markdown!, StringComparison.Ordinal);
            Assert.DoesNotContain("# image-only", result.Markdown!, StringComparison.Ordinal);
            Assert.Equal(2, result.IncludedFileNames.Count);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CombineAsync_Fails_WhenAllFilesSkipped()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string emptyPdf = FixtureFactory.CreateEmptyTextPdf(dir, "blank.pdf");

            CombineResult result = await MarkdownCombiner.CombineAsync([emptyPdf]);

            Assert.False(result.Success);
            Assert.Null(result.Markdown);
            Assert.Single(result.Skipped);
            Assert.Contains("No documents could be combined", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CombineAsync_IncludesOpenTabMarkdown_WithDiskFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string mdPath = Path.Combine(dir, "plan.md");
            await File.WriteAllTextAsync(mdPath, "Plan markdown body.");

            CombineSource tab = CombineSource.FromMarkdown(
                "Manual Search refactor — customer journeys",
                "Imported PDF body text already in the tab.",
                displayKey: "opentab:test");

            CombineResult result = await MarkdownCombiner.CombineAsync(
                [CombineSource.FromPath(mdPath), tab]);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Contains("# plan", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Plan markdown body.", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("# Manual Search refactor — customer journeys", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Imported PDF body text already in the tab.", result.Markdown!, StringComparison.Ordinal);
            Assert.Empty(result.Skipped);
            Assert.Equal(2, result.IncludedFileNames.Count);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CombineAsync_MdOnly_StillWorks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            string a = Path.Combine(dir, "one.md");
            string b = Path.Combine(dir, "two.md");
            await File.WriteAllTextAsync(a, "First.");
            await File.WriteAllTextAsync(b, "Second.");

            CombineResult result = await MarkdownCombiner.CombineAsync([a, b]);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Contains("# one", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("First.", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("# two", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("Second.", result.Markdown!, StringComparison.Ordinal);
            Assert.Contains("---", result.Markdown!, StringComparison.Ordinal);
            Assert.Empty(result.Skipped);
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
