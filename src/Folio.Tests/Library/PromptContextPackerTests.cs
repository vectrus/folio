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

    [Fact]
    public void Pack_KeepsGuidance_ShrinksWebAndMemoryFirst()
    {
        string document = new string('d', 80);
        string library = new string('L', 40);
        string memory = new string('M', 40);
        string web = new string('W', 40);
        string guidance = new string('G', 40);

        var packed = PromptContextPacker.Pack(
            document, library, web, maxInputCharacters: 160, memory, guidance);

        Assert.Equal(guidance, packed.GuidanceMarkdown);
        Assert.True(packed.WebTruncated || packed.MemoryTruncated || packed.LibraryTruncated);
        Assert.True(
            packed.GuidanceMarkdown.Length +
            packed.LibraryMarkdown.Length +
            packed.MemoryMarkdown.Length +
            packed.WebSearchMarkdown.Length <= 80);

        string prompt = PromptContextPacker.AppendOptionalSections(
            "# Document\n\nbody",
            packed.LibraryMarkdown,
            packed.WebSearchMarkdown,
            packed.MemoryMarkdown,
            packed.GuidanceMarkdown);
        Assert.Contains("## Global instruction, rules, and moral", prompt);
        Assert.Contains("## Geometric memory", prompt);
    }
}
