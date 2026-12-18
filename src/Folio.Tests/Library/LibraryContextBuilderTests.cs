using Folio.App.Library;

namespace Folio.Tests.Library;

public class LibraryContextBuilderTests
{
    [Fact]
    public void Build_IncludesAgentBrief_AndSelectedBodies()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Research");
            var a = store.AddMarkdownItem(project.Id, "A", new string('a', 200), LibraryItemKind.Source);
            store.AddMarkdownItem(project.Id, "B", new string('b', 200), LibraryItemKind.Research);

            var all = LibraryContextBuilder.Build(store, project.Id, itemIds: null, maxCharacters: 50_000);
            Assert.True(all.ItemCount >= 1);
            Assert.False(all.Truncated);
            Assert.Contains("Agent brief: Research", all.Markdown);
            Assert.Contains("Selected file bodies", all.Markdown);

            var subset = LibraryContextBuilder.Build(store, project.Id, new[] { a.Id }, maxCharacters: 50_000);
            Assert.Equal(1, subset.ItemCount);
            Assert.Contains("### A (Source)", subset.Markdown);
            Assert.DoesNotContain("### B (Research)", subset.Markdown);

            var tiny = LibraryContextBuilder.Build(store, project.Id, itemIds: null, maxCharacters: 200);
            Assert.True(tiny.Truncated || tiny.Markdown.Length <= 200);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
