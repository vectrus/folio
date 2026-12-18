using Folio.App.Library;

namespace Folio.Tests.Library;

public class PromptContextPackerTests
{
    [Fact]
    public void Pack_KeepsDocument_ShrinksWebFirst()
    {
        string document = new string('d', 100);
        string library = new string('L', 80);
        string web = new string('W', 80);

        var packed = PromptContextPacker.Pack(document, library, web, maxInputCharacters: 180);
        Assert.True(packed.LibraryMarkdown.Length + packed.WebSearchMarkdown.Length <= 80);
        Assert.True(packed.WebTruncated || packed.LibraryTruncated);

        string prompt = PromptContextPacker.AppendOptionalSections(
            "# Document\n\nbody",
            packed.LibraryMarkdown,
            packed.WebSearchMarkdown);
        Assert.Contains("## Local library context", prompt);
    }

    [Fact]
    public void Pack_Throws_WhenDocumentExceedsMax()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PromptContextPacker.Pack(new string('x', 50), null, null, maxInputCharacters: 10));
    }
}
