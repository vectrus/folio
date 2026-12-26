using Folio.App.Library;

namespace Folio.Tests.Library;

public class MemoryLibraryStoreTests
{
    [Fact]
    public void Save_CreatesGeometricMemoryProject_AndIndexesTheItem()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-memlib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var memoryLibrary = new MemoryLibraryStore(store);
            var item = memoryLibrary.Save(
                "Process and Reality",
                "Alfred North Whitehead writes about process, becoming, and actual occasions.",
                LibraryItemKind.Source,
                @"C:\books\whitehead.pdf");

            var project = memoryLibrary.FindProject();
            Assert.NotNull(project);
            Assert.Equal(MemoryLibraryStore.ProjectRole, project!.Role);
            Assert.Equal(LibraryCreatedBy.Memory, item.CreatedBy);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(store, "Whitehead process becoming", maxCharacters: 8_000, mentionText: "see Whitehead");
            Assert.Contains(query.Hits, h => h.Node.Title == "Process and Reality");
            Assert.Contains("actual occasions", query.Markdown);

            var again = memoryLibrary.Save(
                "Process and Reality",
                "Alfred North Whitehead writes about process, becoming, and actual occasions.",
                LibraryItemKind.Source,
                @"C:\books\whitehead.pdf");
            Assert.Equal(item.Id, again.Id);
            Assert.Single(memoryLibrary.FindProject()!.Items);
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
