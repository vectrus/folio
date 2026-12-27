using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG7Tests
{
    [Fact]
    public void Analysis_MakesNoNetworkOrModelCall()
    {
        string source = File.ReadAllText(FindAppFile("GeometricMemoryAnalyzer.cs"));
        Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Ollama", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WebSearch", source, StringComparison.Ordinal);
        WithPlanted((store, memory) =>
        {
            var report = GeometricMemoryAnalyzer.Analyze(store, memory);
            Assert.Contains("term overlap, not understanding", report.Method, StringComparison.Ordinal);
            Assert.Contains("question for thought, not a finding", report.Method, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void PlantedClustersBridgeOrphanAndDuplicate_AreFound()
    {
        WithPlanted((store, memory) =>
        {
            var report = GeometricMemoryAnalyzer.Analyze(store, memory);
            Assert.Contains(report.Lines, l => l.Section == "Themes");
            Assert.Contains(report.Lines, l => l.Section == "Bridges" && l.Text.Contains("Bridge notes", StringComparison.Ordinal));
            Assert.Contains(report.Lines, l => l.Section == "Orphans" && l.Text.Contains("Orphan zeolite", StringComparison.Ordinal));
            Assert.Contains(report.Lines, l => l.Section == "Near-duplicates" &&
                                               l.Text.Contains("Canal notes", StringComparison.Ordinal) &&
                                               l.Text.Contains("Canal summary", StringComparison.Ordinal));
            Assert.Contains(report.Lines, l => l.Section == "Possible gaps" && l.Text.Contains("question, not a finding", StringComparison.Ordinal));
            Assert.Contains(report.Lines, l => l.Section == "Source balance");
            Assert.Contains(report.Lines, l => l.Section == "Health");
        });
    }

    [Fact]
    public void Analysis_DoesNotHideMergeOrDelete()
    {
        WithPlanted((store, memory) =>
        {
            int before = store.ListProjects().Sum(p => p.Items.Count);
            int hiddenBefore = store.ListHiddenFromMemory().Count;
            GeometricMemoryAnalyzer.Analyze(store, memory);
            Assert.Equal(before, store.ListProjects().Sum(p => p.Items.Count));
            Assert.Equal(hiddenBefore, store.ListHiddenFromMemory().Count);
        });
    }

    [Fact]
    public void SavedReport_DoesNotAppearInLaterQueries()
    {
        WithPlanted((store, memory) =>
        {
            var report = GeometricMemoryAnalyzer.Analyze(store, memory);
            GeometricMemoryAnalyzer.SaveReportHidden(store, report.ToMarkdown());
            memory.EnsureCurrent(store);
            var query = memory.Query(store, "Folio memory analysis clusters bridges orphans", 8_000);
            Assert.DoesNotContain(query.Hits, h => h.Node.Title == "Memory analysis");
            Assert.DoesNotContain(memory.Load().Nodes, n => n.Title == "Memory analysis");
        });
    }

    [Fact]
    public void UnchangedLibrary_GivesStableAnalysis()
    {
        WithPlanted((store, memory) =>
        {
            var first = GeometricMemoryAnalyzer.Analyze(store, memory).ToMarkdown();
            var second = GeometricMemoryAnalyzer.Analyze(store, memory).ToMarkdown();
            Assert.Equal(first, second);
        });
    }

    [Fact]
    public void SelectedNodes_BecomeResearchSessionSources()
    {
        WithPlanted((store, memory) =>
        {
            var index = memory.Load();
            var node = index.Nodes.First(n => n.Title == "LFP alpha");
            var sources = GeometricMemoryAnalyzer.ToSessionSources(store, index, new[] { node.Id });
            var source = Assert.Single(sources);
            Assert.Equal("LFP alpha", source.Title);
            Assert.Equal(node.ItemId, source.LibraryItemId);
            Assert.Contains("lithium iron phosphate", source.Markdown, StringComparison.OrdinalIgnoreCase);

            var bag = new SessionSourceBag();
            Assert.True(bag.TryAdd(source));
            Assert.Contains(bag.Sources, s => s.Title == "LFP alpha");
        });
    }

    [Fact]
    public void MemoryWindow_AnalyzeButtonExists()
    {
        string xaml = File.ReadAllText(FindAppFile("MemoryWindow.xaml"));
        Assert.Contains("Analyze memory…", xaml, StringComparison.Ordinal);
        string analyze = File.ReadAllText(FindAppFile("MemoryAnalyzeWindow.xaml"));
        Assert.Contains("Discuss this theme", analyze, StringComparison.Ordinal);
        Assert.Contains("Add to session", analyze, StringComparison.Ordinal);
        Assert.Contains("Hide selected duplicate", analyze, StringComparison.Ordinal);
    }

    private static void WithPlanted(Action<LibraryStore, GeometricMemoryStore> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-g7-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var alpha = store.CreateProject("Alpha");
            var beta = store.CreateProject("Beta");
            var gamma = store.CreateProject("Gamma");
            store.AddMarkdownItem(alpha.Id, "LFP alpha", "Lithium iron phosphate thermal stability and cycle life.", LibraryItemKind.Source);
            store.AddMarkdownItem(alpha.Id, "LFP pack", "Lithium iron phosphate pack thermal stability and battery management.", LibraryItemKind.Source);
            store.AddMarkdownItem(beta.Id, "Sourdough loaf", "Sourdough starter flour water loaf crumb crust.", LibraryItemKind.Source);
            store.AddMarkdownItem(beta.Id, "Sourdough bake", "Sourdough starter needs flour and water until the loaf rises.", LibraryItemKind.Source);
            store.AddMarkdownItem(
                gamma.Id,
                "Bridge notes",
                "Lithium iron phosphate thermal stability meets sourdough starter flour water in the workshop notes.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(gamma.Id, "Orphan zeolite", "Zeolite catalyst pores adsorb hexane in a dry column.", LibraryItemKind.Source);
            store.AddMarkdownItem(alpha.Id, "Canal notes", "Canal tolls in Delft were recorded beside the observatory stairs.", LibraryItemKind.Source);
            store.AddMarkdownItem(
                beta.Id,
                "Canal summary",
                "Canal tolls in Delft were recorded beside the observatory stairs. Summary.",
                LibraryItemKind.Summarize,
                createdBy: LibraryCreatedBy.Summarize);
            store.AddMarkdownItem(alpha.Id, "Harbour crane", "Harbour crane lifts containers beside the quay at dawn.", LibraryItemKind.Source);
            store.AddMarkdownItem(beta.Id, "Harbour tax", "Harbour tax was paid in silver coins after the market closed.", LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            action(store, memory);
        }
        finally
        {
            GeometricMemoryStore.ResetSnapshotsForTests(root);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static string FindAppFile(string name)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "src", "Folio.App", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            string nested = Path.Combine(dir, name);
            if (File.Exists(nested))
            {
                return nested;
            }

            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }

        string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Folio.App", name));
        if (File.Exists(repo))
        {
            return repo;
        }

        string library = Path.Combine(@"c:\Users\juliu\Documents\projects\mdreader\src\Folio.App\Library", name);
        if (File.Exists(library))
        {
            return library;
        }

        return Path.Combine(@"c:\Users\juliu\Documents\projects\mdreader\src\Folio.App", name);
    }
}
