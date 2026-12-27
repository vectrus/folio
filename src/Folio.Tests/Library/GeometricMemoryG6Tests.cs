using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG6Tests
{
    private const double G1RecallAt5 = 0.935;
    private const double G1Mrr = 0.983;
    private const double BaselineRecallAt5 = 0.891;
    private const double BaselineMrr = 0.908;

    [Fact]
    public void TextChunker_StillSplitsForSummaries()
    {
        string text = string.Join("\n\n", Enumerable.Range(1, 8).Select(i => "Paragraph " + i + " " + new string('a', 40)));
        IReadOnlyList<string> chunks = TextChunker.Split(text, chunkSize: 120, overlap: 20);
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 120));
    }

    [Fact]
    public void DeepFact_IsFound_AndExcerptContainsIt()
    {
        WithEval((store, memory) =>
        {
            var result = memory.Query(
                store,
                "hidden inventory observatory stairs vault key",
                maxCharacters: 12_000,
                topK: 5);
            var hit = Assert.Single(result.Hits, h => h.Node.Title == "The Delft Chronicle");
            Assert.Contains(GeometricMemoryEvalSet.DeepFact, hit.Excerpt, StringComparison.Ordinal);
            Assert.DoesNotContain("Title page. Printed for the city archive", hit.Excerpt, StringComparison.Ordinal);
            Assert.Contains(GeometricMemoryEvalSet.DeepFact, result.Markdown, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(hit.Heading) && string.IsNullOrWhiteSpace(hit.Origin));
            Assert.Contains("Origin:", result.Markdown, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void RetrievalQuality_BeatsBaselineAndG1()
    {
        WithEval((store, memory) =>
        {
            var result = GeometricMemoryRetrievalEval.Measure(store, memory);
            Assert.True(result.DeepExcerptContainsFact, "Deep-fact excerpt missed the vault key.");
            Assert.True(result.RecallAt5 > BaselineRecallAt5, $"recall@5 {result.RecallAt5:0.000} did not beat baseline");
            Assert.True(result.MeanReciprocalRank > BaselineMrr, $"mrr {result.MeanReciprocalRank:0.000} did not beat baseline");
            Assert.True(result.RecallAt5 > G1RecallAt5, $"recall@5 {result.RecallAt5:0.000} did not beat G1 {G1RecallAt5:0.000}");
            Assert.True(result.MeanReciprocalRank > G1Mrr, $"mrr {result.MeanReciprocalRank:0.000} did not beat G1 {G1Mrr:0.000}");
        });
    }

    [Fact]
    public void OneDocument_DoesNotFillBudget_WhenOthersAreRelevant()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Budget");
            string longBody = "# Alpha battery\n\nLithium iron phosphate thermal stability. " + new string('A', 1800);
            store.AddMarkdownItem(project.Id, "Long LFP notes", longBody, LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Short LFP pack",
                "# Pack\n\nLithium iron phosphate cells and thermal stability in the pack.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Sourdough starter",
                "Feed flour and water until the loaf rises.",
                LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(
                store,
                "lithium iron phosphate thermal stability",
                maxCharacters: 900,
                topK: 6,
                excerptChars: 700,
                mentionedExcerptChars: 800);

            Assert.Contains(query.Hits, h => h.Node.Title == "Long LFP notes");
            Assert.Contains(query.Hits, h => h.Node.Title == "Short LFP pack");
            Assert.Contains("Long LFP notes", query.Markdown, StringComparison.Ordinal);
            Assert.Contains("Short LFP pack", query.Markdown, StringComparison.Ordinal);
            Assert.True(query.Markdown.Length <= 900, $"markdown length {query.Markdown.Length}");
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void SourceAndSummary_AreRelated_NotIndependent()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Origins");
            var source = store.AddMarkdownItem(
                project.Id,
                "Canal toll ledger",
                "# Ledger\n\nCanal tolls in Delft were recorded beside the observatory stairs.",
                LibraryItemKind.Source,
                createdBy: LibraryCreatedBy.User);
            store.AddMarkdownItem(
                project.Id,
                "Canal toll summary",
                "# Summary\n\nCanal tolls in Delft were recorded beside the observatory stairs.",
                LibraryItemKind.Summarize,
                derivedFromItemIds: new[] { source.Id },
                createdBy: LibraryCreatedBy.Summarize);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(store, "canal tolls Delft observatory stairs", maxCharacters: 8_000, topK: 6);
            Assert.Contains(query.Hits, h => h.Node.Title == "Canal toll ledger");
            Assert.Contains(query.Hits, h => h.Node.Title == "Canal toll summary");
            var summary = query.Hits.First(h => h.Node.Title == "Canal toll summary");
            Assert.Contains("model-made", summary.Origin, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not an independent source", summary.RelatedTo ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Related:", query.Markdown, StringComparison.Ordinal);
            int sourceIndex = query.Hits.ToList().FindIndex(h => h.Node.Title == "Canal toll ledger");
            int summaryIndex = query.Hits.ToList().FindIndex(h => h.Node.Title == "Canal toll summary");
            Assert.True(sourceIndex >= 0 && summaryIndex >= 0);
            if (Math.Abs(query.Hits[sourceIndex].Similarity - query.Hits[summaryIndex].Similarity) <= 0.03)
            {
                Assert.True(sourceIndex < summaryIndex);
            }
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Exclusions_StillHideAttachedProjectsAndItems()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var attached = store.CreateProject("Attached");
            var other = store.CreateProject("Other");
            var local = store.AddMarkdownItem(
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
            var byProject = memory.Query(
                store,
                "hydrogen electrolysis platinum catalysts",
                maxCharacters: 8_000,
                excludeProjectIds: new[] { attached.Id });
            Assert.DoesNotContain(byProject.Hits, h => h.Node.ProjectId == attached.Id);
            Assert.Contains(byProject.Hits, h => h.Node.ProjectId == other.Id);

            var byItem = memory.Query(
                store,
                "hydrogen electrolysis platinum catalysts",
                maxCharacters: 8_000,
                excludeNodeIds: new[] { GeometricMemoryMath.NodeId(attached.Id, local.Id) });
            Assert.DoesNotContain(byItem.Hits, h => h.Node.ItemId == local.Id);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void CharacterLimit_AlwaysHolds()
    {
        WithEval((store, memory) =>
        {
            foreach (int limit in new[] { 80, 200, 420, 900 })
            {
                var result = memory.Query(
                    store,
                    "lithium iron phosphate thermal stability",
                    maxCharacters: limit,
                    topK: 6);
                Assert.True(result.Markdown.Length <= limit, $"limit {limit} got {result.Markdown.Length}");
            }
        });
    }

    [Fact]
    public void ResearchRedTeamDiscussBlogAndTransfer_ReceivePassageContext()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            store.EnsureInitialized();
            var project = store.CreateProject("Sessions");
            store.AddMarkdownItem(
                project.Id,
                "The Delft Chronicle",
                GeometricMemoryEvalSet.Documents.Single(d => d.Id == "long-book-en").Markdown,
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Sourdough starter",
                "Feed flour and water until the loaf rises.",
                LibraryItemKind.Source);

            var settings = new AppSettings { LibraryRootPath = root, MaxInputCharacters = 50_000 };
            foreach (string window in new[] { "Research", "Red-team", "Discuss", "Blog", "Cross-project" })
            {
                var assist = SessionAssistContext.Build(
                    settings,
                    "Working notes for " + window,
                    "hidden inventory observatory stairs vault key",
                    attachLibrary: false,
                    projectId: project.Id,
                    itemIds: null,
                    includeMemory: true,
                    includeGuidance: false,
                    webSearchEnabled: false,
                    libraryStore: store);
                Assert.Contains(GeometricMemoryEvalSet.DeepFact, assist.MemoryMarkdown ?? string.Empty, StringComparison.Ordinal);
                Assert.True((assist.MemoryMarkdown ?? string.Empty).Length <= settings.ClampMaxInputCharacters());
            }

            var memory = GeometricMemoryStore.ForLibrary(store);
            var transfer = memory.Query(store, "Review hidden inventory observatory stairs vault key", 8_000);
            Assert.Contains(transfer.Hits, h => h.Node.Title == "The Delft Chronicle");
            Assert.Contains("geometric memory", transfer.Markdown, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void LongQueryDocument_UsesQuestionOverBoilerplate()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("LongQuery");
            store.AddMarkdownItem(
                project.Id,
                "The Delft Chronicle",
                GeometricMemoryEvalSet.Documents.Single(d => d.Id == "long-book-en").Markdown,
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Sourdough starter",
                "Feed flour and water until the loaf rises.",
                LibraryItemKind.Source);

            string longDoc = string.Join("\n\n", Enumerable.Range(1, 30).Select(i =>
                "Boilerplate planning notes about dinner, seating, and the shopping list item " + i + "."));
            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(
                store,
                longDoc,
                maxCharacters: 8_000,
                mentionText: "Where is the vault key in the hidden inventory?");
            var hit = Assert.Single(query.Hits, h => h.Node.Title == "The Delft Chronicle");
            Assert.Contains(GeometricMemoryEvalSet.DeepFact, hit.Excerpt, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Passages_KeepHeadingAndRange()
    {
        string markdown = "# Book\n\nPreface about weather.\n\n## Hidden inventory\n\n" + GeometricMemoryEvalSet.DeepFact;
        var passages = GeometricMemoryPassages.Split("p/i", markdown);
        Assert.Contains(passages, p => p.Heading.Contains("Hidden inventory", StringComparison.Ordinal));
        var hit = passages.First(p => GeometricMemoryPassages.Slice(markdown, p.Start, p.Length)
            .Contains(GeometricMemoryEvalSet.DeepFact, StringComparison.Ordinal));
        Assert.True(hit.Length > 0);
        Assert.InRange(hit.Start, 0, markdown.Length);
    }

    private static void WithEval(Action<LibraryStore, GeometricMemoryStore> action)
    {
        string root = NewRoot();
        try
        {
            var store = GeometricMemoryRetrievalEval.BuildEvalLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            action(store, memory);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-mem-g6-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        GeometricMemoryStore.ResetSnapshotsForTests(root);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
