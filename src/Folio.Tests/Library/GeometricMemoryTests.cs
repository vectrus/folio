using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryTests
{
    [Fact]
    public void SimilarItems_AcrossProjects_BecomeNeighbors()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var alpha = store.CreateProject("Alpha");
            var beta = store.CreateProject("Beta");
            var gamma = store.CreateProject("Gamma");

            store.AddMarkdownItem(
                alpha.Id,
                "Battery chemistry",
                "# Lithium iron phosphate\n\nLFP battery cells prefer thermal stability and long cycle life.",
                LibraryItemKind.Source);
            var related = store.AddMarkdownItem(
                beta.Id,
                "LFP pack notes",
                "# Pack design\n\nLithium iron phosphate cells trade energy density for thermal stability.",
                LibraryItemKind.Research);
            store.AddMarkdownItem(
                gamma.Id,
                "Sourdough starter",
                "# Bread\n\nFeed the starter with flour and water until the loaf rises.",
                LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var index = memory.Load();
            Assert.Equal(3, index.NodeCount);

            var relatedNode = index.Nodes.Single(n => n.ItemId == related.Id);
            Assert.NotEmpty(relatedNode.Neighbors);

            var neighborTitles = relatedNode.Neighbors
                .Select(n => index.Nodes.First(x => x.Id == n.NodeId).Title)
                .ToList();
            Assert.Contains("Battery chemistry", neighborTitles);

            var query = memory.Query(
                store,
                "Review lithium iron phosphate thermal stability",
                maxCharacters: 8_000);
            Assert.Contains(query.Hits, h => h.Node.Title == "Battery chemistry" || h.Node.Title == "LFP pack notes");
            Assert.DoesNotContain(query.Hits, h => h.Node.Title == "Sourdough starter");
            Assert.Contains("geometric memory", query.Markdown, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void RemoveItem_AndDeleteProject_UpdateMemory()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Temp");
            var keep = store.AddMarkdownItem(project.Id, "Keep", "alpha beta gamma unique-keep", LibraryItemKind.Source);
            var drop = store.AddMarkdownItem(project.Id, "Drop", "delta epsilon unique-drop", LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            Assert.Equal(2, memory.Load().NodeCount);

            store.RemoveItem(project.Id, drop.Id);
            var afterRemove = memory.Load();
            Assert.Equal(1, afterRemove.NodeCount);
            Assert.Equal(keep.Id, afterRemove.Nodes[0].ItemId);

            store.DeleteProject(project.Id);
            Assert.Equal(0, memory.Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Query_CanExcludeAttachedProject()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var attached = store.CreateProject("Attached");
            var other = store.CreateProject("Other");
            store.AddMarkdownItem(
                attached.Id,
                "Local hydrogen notes",
                "Hydrogen electrolysis uses renewable electricity and platinum catalysts.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                other.Id,
                "Catalyst memo",
                "Platinum catalysts remain common in hydrogen electrolysis research.",
                LibraryItemKind.Research);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(
                store,
                "hydrogen electrolysis platinum catalysts",
                maxCharacters: 8_000,
                excludeProjectIds: new[] { attached.Id });

            Assert.DoesNotContain(query.Hits, h => h.Node.ProjectId == attached.Id);
            Assert.Contains(query.Hits, h => h.Node.ProjectId == other.Id);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Query_FindsBookByMentionedTitle_AndReturnsLongerExcerpt()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Books");
            string body = "Alfred North Whitehead argues that reality is process. " + new string('x', 600);
            store.AddMarkdownItem(project.Id, "Process and Reality", body, LibraryItemKind.Source);
            store.AddMarkdownItem(project.Id, "Sourdough starter", "Feed flour and water.", LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(
                store,
                "planning conversation about a blog post",
                maxCharacters: 12_000,
                mentionText: "What does Whitehead say in Process and Reality?");

            var hit = Assert.Single(query.Hits, h => h.Node.Title == "Process and Reality");
            Assert.True(hit.Excerpt.Length > 420);
            Assert.Contains("reality is process", hit.Excerpt);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ExistingLibraryItems_RebuildWhenMemoryMissing()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Legacy");
            store.AddMarkdownItem(project.Id, "Legacy item", "photosynthesis chlorophyll sunlight", LibraryItemKind.Source);

            string memoryDir = Path.Combine(root, "memory");
            if (Directory.Exists(memoryDir))
            {
                Directory.Delete(memoryDir, recursive: true);
            }

            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            Assert.Equal(1, memory.Load().NodeCount);
            Assert.True(File.Exists(memory.BriefPath));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
