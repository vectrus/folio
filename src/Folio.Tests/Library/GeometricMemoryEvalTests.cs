using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryEvalTests
{
    [Fact]
    public void EvaluationSet_HasDutchEnglishDocumentsAndQueries()
    {
        Assert.InRange(GeometricMemoryEvalSet.Documents.Count, 28, 42);
        Assert.InRange(GeometricMemoryEvalSet.Queries.Count, 24, 42);
        Assert.Contains(GeometricMemoryEvalSet.Documents, d => d.Language == "nl");
        Assert.Contains(GeometricMemoryEvalSet.Documents, d => d.Language == "en");
        Assert.Contains(GeometricMemoryEvalSet.Queries, q => q.Language == "nl");
        Assert.Contains(GeometricMemoryEvalSet.Documents, d => d.Id == "long-book-en");
        Assert.Contains(GeometricMemoryEvalSet.Documents, d => d.Id == "photo-b-en");
        Assert.Contains(GeometricMemoryEvalSet.Queries, q => q.ExpectedIds.Contains("long-book-en"));
    }

    [Fact]
    public void RetrievalEval_ReportsRecallAndMrr_OnTemporaryLibrary()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-eval-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = GeometricMemoryRetrievalEval.BuildEvalLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);

            var result = GeometricMemoryRetrievalEval.Measure(store, memory);
            Assert.Equal(GeometricMemoryEvalSet.Documents.Count, result.NodeCount);
            Assert.InRange(result.RecallAt5, 0, 1);
            Assert.InRange(result.MeanReciprocalRank, 0, 1);
            Assert.True(result.QueryCount >= 24);

            var diagnostics = GeometricMemoryRetrievalEval.Diagnose(store, memory);
            Assert.Equal(result.NodeCount, diagnostics.NodeCount);

            Console.WriteLine(
                $"MEMORY_EVAL docs={result.DocumentCount} queries={result.QueryCount} " +
                $"recall@5={result.RecallAt5:0.000} mrr={result.MeanReciprocalRank:0.000} " +
                $"dutchRecall@5={result.DutchRecallAt5:0.000} dutchMrr={result.DutchMeanReciprocalRank:0.000} " +
                $"deepExcerpt={result.DeepExcerptContainsFact} misses={result.Misses.Count}");
            Console.WriteLine(
                $"MEMORY_DIAG nodes={diagnostics.NodeCount} unitCircle={diagnostics.NodesOnUnitCircle} " +
                $"nlUnrelated={diagnostics.DutchUnrelatedPoetryVsStamppot:0.000} " +
                $"nlGrammarUnrelated={diagnostics.DutchGrammarHeavyUnrelated:0.000} " +
                $"nlRelated={diagnostics.DutchRelatedWarmtepompVsIsolatie:0.000} " +
                $"enRelated={diagnostics.EnglishRelatedLfpVsPack:0.000} " +
                $"enUnrelated={diagnostics.EnglishUnrelatedSourdoughVsCycling:0.000} " +
                $"shopPair={diagnostics.ShopBoilerplatePair:0.000} " +
                $"titleBoost={diagnostics.TitleBoostHitsOnIncidentalQuery} " +
                $"cafeDiacritic={diagnostics.CafeKeptDiacriticToken} cafeCaf={diagnostics.CafeSplitToCaf} " +
                $"queryMs={diagnostics.WarmQueryMilliseconds:0.0}");
            foreach (string miss in result.Misses)
            {
                Console.WriteLine("MEMORY_MISS " + miss);
            }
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
