using System.Text.Json;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class LibraryDedupTests
{
    [Fact]
    public void AddMarkdownItem_SameBodyTwiceInOneProject_ReusesTheFirstCopy()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Notes");
            var first = store.AddMarkdownItemDetailed(
                project.Id,
                "combined",
                "The Stoic Architect searches for a just life.",
                LibraryItemKind.Source,
                sourceHint: @"C:\books\combined.md");
            var second = store.AddMarkdownItemDetailed(
                project.Id,
                "combined again",
                "The Stoic Architect searches for a just life.",
                LibraryItemKind.Source,
                sourceHint: @"C:\books\combined.md");

            Assert.False(first.Reused);
            Assert.True(second.Reused);
            Assert.False(second.Linked);
            Assert.Equal(first.Item.Id, second.Item.Id);
            Assert.Single(store.GetProject(project.Id)!.Items);
            Assert.Equal(1, GeometricMemoryStore.ForLibrary(store).Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void AddMarkdownItem_SameFileInAnotherProject_CreatesInternalLink()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var memory = store.CreateProject("Geometric memory", role: MemoryLibraryStore.ProjectRole);
            var blog = store.CreateProject("Blog posts");
            var canonical = store.AddMarkdownItem(
                memory.Id,
                "combined",
                "The Stoic Architect searches for a just life.",
                LibraryItemKind.Source,
                sourceHint: @"C:\books\combined.md");

            var linked = store.AddMarkdownItemDetailed(
                blog.Id,
                "combined",
                "The Stoic Architect searches for a just life.",
                LibraryItemKind.Source,
                sourceHint: @"C:\books\combined.md",
                createdBy: LibraryCreatedBy.Research);

            Assert.True(linked.Reused);
            Assert.True(linked.Linked);
            Assert.True(linked.Item.IsLink);
            Assert.Equal(canonical.Id, linked.Item.LinkedItemId);
            Assert.Equal(
                "The Stoic Architect searches for a just life.",
                store.ReadItemMarkdown(blog.Id, linked.Item.Id));
            Assert.Single(store.GetProject(memory.Id)!.Items);
            Assert.Single(store.GetProject(blog.Id)!.Items);
            Assert.Equal(1, GeometricMemoryStore.ForLibrary(store).Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void MemorySave_DoesNotCopyAnItemAlreadyInTheLibrary()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var blog = store.CreateProject("Blog posts");
            var existing = store.AddMarkdownItem(
                blog.Id,
                "Dossier",
                "Seneca, Kristensen, and two days without AI.",
                LibraryItemKind.Source,
                sourceHint: "pasted:ABC");

            var memoryLibrary = new MemoryLibraryStore(store);
            var saved = memoryLibrary.Save(
                "Dossier",
                "Seneca, Kristensen, and two days without AI.",
                LibraryItemKind.Source,
                "pasted:ABC");

            Assert.Equal(existing.Id, saved.Id);
            Assert.Empty(memoryLibrary.FindProject()?.Items ?? new List<LibraryItem>());
            Assert.Equal(1, GeometricMemoryStore.ForLibrary(store).Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void EnsureInitialized_CollapsesExistingDuplicateCopiesIntoLinks()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            store.EnsureInitialized();
            var memory = store.CreateProject("Geometric memory", role: MemoryLibraryStore.ProjectRole);
            var blog = store.CreateProject("Blog posts");

            WriteLegacyItem(store, memory.Id, "mem-a", "combined", "Same book body.", @"C:\books\combined.md", DateTimeOffset.UtcNow.AddMinutes(-10));
            WriteLegacyItem(store, memory.Id, "mem-b", "combined", "Same book body.", @"C:\books\combined.md", DateTimeOffset.UtcNow);
            WriteLegacyItem(store, blog.Id, "blog-a", "combined", "Same book body.", @"C:\books\combined.md", DateTimeOffset.UtcNow.AddMinutes(1));

            string indexPath = Path.Combine(root, LibraryStore.RecordsFolderName, "library.json");
            var index = JsonSerializer.Deserialize<LibraryIndex>(File.ReadAllText(indexPath))!;
            index.DedupVersion = 0;
            File.WriteAllText(indexPath, JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = true }));

            var reopened = new LibraryStore(root);
            reopened.EnsureInitialized();

            var memoryProject = reopened.GetProject(memory.Id)!;
            var blogProject = reopened.GetProject(blog.Id)!;
            Assert.Single(memoryProject.Items);
            Assert.Equal("mem-a", memoryProject.Items[0].Id);
            Assert.False(memoryProject.Items[0].IsLink);
            Assert.Single(blogProject.Items);
            Assert.True(blogProject.Items[0].IsLink);
            Assert.Equal("mem-a", blogProject.Items[0].LinkedItemId);
            Assert.Equal("Same book body.", reopened.ReadItemMarkdown(blog.Id, "blog-a"));
            Assert.Equal(1, GeometricMemoryStore.ForLibrary(reopened).Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void WriteLegacyItem(
        LibraryStore store,
        string projectId,
        string itemId,
        string title,
        string markdown,
        string sourceHint,
        DateTimeOffset createdUtc)
    {
        var project = store.GetProject(projectId)!;
        project.Items.Add(new LibraryItem
        {
            Id = itemId,
            Title = title,
            Kind = LibraryItemKind.Source,
            CreatedUtc = createdUtc,
            SourceHint = sourceHint,
            CharCount = markdown.Length,
            Blurb = markdown,
        });
        string dir = Path.Combine(store.GetProjectDirectory(projectId), "files");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, itemId + ".md"), markdown);
        File.WriteAllText(
            Path.Combine(store.GetProjectDirectory(projectId), "project.json"),
            JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-dedup-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
