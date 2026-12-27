using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG1Tests
{
    private const double BaselineRecallAt5 = 0.891;
    private const double BaselineMrr = 0.908;
    private const double BaselineDutchRecallAt5 = 0.867;
    private const double BaselineDutchMrr = 0.955;

    [Fact]
    public void UnrelatedDutchGrammarTexts_ScoreBelowQueryThreshold()
    {
        WithEval((store, memory) =>
        {
            var diagnostics = GeometricMemoryRetrievalEval.Diagnose(store, memory);
            Assert.True(
                diagnostics.DutchGrammarHeavyUnrelated < GeometricMemoryMath.MinQuerySimilarity,
                $"Unrelated Dutch pair scored {diagnostics.DutchGrammarHeavyUnrelated:0.000}");
        });
    }

    [Fact]
    public void RelatedDutchTexts_RemainNeighbors()
    {
        WithEval((store, memory) =>
        {
            var index = memory.Load();
            var warmtepomp = index.Nodes.Single(n => n.Title == "Warmtepomp in huis");
            var neighborTitles = warmtepomp.Neighbors
                .Select(n => index.Nodes.First(x => x.Id == n.NodeId).Title)
                .ToList();
            Assert.Contains("Isolatie en warmtepomp", neighborTitles);

            var diagnostics = GeometricMemoryRetrievalEval.Diagnose(store, memory);
            Assert.True(diagnostics.DutchRelatedWarmtepompVsIsolatie >= GeometricMemoryMath.MinQuerySimilarity);
        });
    }

    [Fact]
    public void LongDocumentQuery_DoesNotBoostIncidentalTitleWords()
    {
        WithEval((store, memory) =>
        {
            string longQuery =
                "This research document discusses lithium iron phosphate batteries and pack design. " +
                "The chronicle of the lab visit is unfinished, and the word reality appears once. " +
                new string('x', 400);
            var query = memory.Query(store, longQuery, maxCharacters: 12_000, topK: 10);
            var chronicle = query.Hits.FirstOrDefault(h => h.Node.Title == "The Delft Chronicle");
            Assert.True(chronicle is null || chronicle.Similarity < 0.42);
            Assert.True(chronicle is null || chronicle.Excerpt.Length <= 420);
            var books = query.Hits.FirstOrDefault(h => h.Node.Title == "Process and Reality");
            Assert.True(books is null || books.Excerpt.Length <= 420);
        });
    }

    [Fact]
    public void MentionedBookTitle_StillReturnsLongerExcerpt()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-g1-" + Guid.NewGuid().ToString("N"));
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
    public void SkillRouter_KeepsLegacyTokenizerBehaviour()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Kant and the categorical imperative",
            "This philosophy essay asks whether a maxim can be willed as a universal law. Ethics and Kant are the subject.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.PhilosophyId, result.MatchedSkill?.Id);

        var legacy = GeometricMemoryMath.BuildTermFrequency("Café in Utrecht serveert koffie");
        Assert.False(legacy.ContainsKey("cafe"));
        var memoryTf = GeometricMemoryMath.BuildMemoryTermFrequency("Café in Utrecht serveert koffie");
        Assert.True(memoryTf.ContainsKey("cafe"));
        Assert.False(memoryTf.ContainsKey("caf"));
    }

    [Fact]
    public void RetrievalQuality_MeetsOrBeatsBaseline_AndImprovesDutch()
    {
        WithEval((store, memory) =>
        {
            var result = GeometricMemoryRetrievalEval.Measure(store, memory);
            Assert.True(result.RecallAt5 + 1e-9 >= BaselineRecallAt5, $"recall@5 {result.RecallAt5:0.000}");
            Assert.True(result.MeanReciprocalRank + 1e-9 >= BaselineMrr, $"mrr {result.MeanReciprocalRank:0.000}");
            Assert.True(
                result.DutchRecallAt5 > BaselineDutchRecallAt5 || result.DutchMeanReciprocalRank > BaselineDutchMrr,
                $"Dutch recall {result.DutchRecallAt5:0.000} mrr {result.DutchMeanReciprocalRank:0.000}");
        });
    }

    [Fact]
    public void ShopBoilerplate_IsDownWeighted()
    {
        WithEval((store, memory) =>
        {
            var diagnostics = GeometricMemoryRetrievalEval.Diagnose(store, memory);
            Assert.True(
                diagnostics.ShopBoilerplatePair < 0.30,
                $"Shop pair scored {diagnostics.ShopBoilerplatePair:0.000}");
            Assert.DoesNotContain("winkelwagen", diagnostics.ShopConcepts);
        });
    }

    private static void WithEval(Action<LibraryStore, GeometricMemoryStore> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-g1-eval-" + Guid.NewGuid().ToString("N"));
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

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
