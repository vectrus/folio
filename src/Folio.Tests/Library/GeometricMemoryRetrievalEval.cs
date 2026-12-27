using System.Diagnostics;
using Folio.App.Library;

namespace Folio.Tests.Library;

internal static class GeometricMemoryRetrievalEval
{
    public static RetrievalEvalResult Measure(LibraryStore store, GeometricMemoryStore memory, int topK = 5)
    {
        var docsById = GeometricMemoryEvalSet.Documents.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var index = memory.Load();
        var titleToEvalId = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var doc in GeometricMemoryEvalSet.Documents)
        {
            titleToEvalId[doc.Title] = doc.Id;
        }

        int queries = 0;
        int relevantHits = 0;
        int relevantTotal = 0;
        double reciprocalSum = 0;
        int dutchQueries = 0;
        int dutchRelevantHits = 0;
        int dutchRelevantTotal = 0;
        double dutchReciprocalSum = 0;
        var misses = new List<string>();
        var deepExcerptHit = false;

        foreach (var query in GeometricMemoryEvalSet.Queries)
        {
            queries++;
            var result = memory.Query(
                store,
                query.Text,
                maxCharacters: 12_000,
                topK: topK,
                mentionText: query.MentionText);

            // A near-duplicate shares the place of the hit that names it.
            var rankedIds = result.Hits
                .SelectMany(h => (h.AlsoStoredAs ?? []).Prepend(h.Node))
                .Select(n => titleToEvalId.TryGetValue(n.Title, out string? id) ? id : n.Title)
                .ToList();

            var expected = new HashSet<string>(query.ExpectedIds, StringComparer.Ordinal);
            relevantTotal += expected.Count;
            int found = rankedIds.Count(id => expected.Contains(id));
            relevantHits += found;

            int rank = 0;
            for (int i = 0; i < rankedIds.Count; i++)
            {
                if (expected.Contains(rankedIds[i]))
                {
                    rank = i + 1;
                    break;
                }
            }

            double rr = rank == 0 ? 0 : 1.0 / rank;
            reciprocalSum += rr;
            if (rank == 0)
            {
                misses.Add($"{query.Text} => [{string.Join(", ", rankedIds)}]");
            }

            if (string.Equals(query.Language, "nl", StringComparison.Ordinal))
            {
                dutchQueries++;
                dutchRelevantTotal += expected.Count;
                dutchRelevantHits += found;
                dutchReciprocalSum += rr;
            }

            if (string.Equals(query.Text, "hidden inventory observatory stairs vault key", StringComparison.Ordinal))
            {
                var hit = result.Hits.FirstOrDefault(h => h.Node.Title == docsById["long-book-en"].Title);
                deepExcerptHit = hit is not null &&
                    hit.Excerpt.Contains(GeometricMemoryEvalSet.DeepFact, StringComparison.Ordinal);
            }
        }

        return new RetrievalEvalResult(
            DocumentCount: GeometricMemoryEvalSet.Documents.Count,
            QueryCount: queries,
            RecallAt5: relevantTotal == 0 ? 0 : relevantHits / (double)relevantTotal,
            MeanReciprocalRank: queries == 0 ? 0 : reciprocalSum / queries,
            DutchQueryCount: dutchQueries,
            DutchRecallAt5: dutchRelevantTotal == 0 ? 0 : dutchRelevantHits / (double)dutchRelevantTotal,
            DutchMeanReciprocalRank: dutchQueries == 0 ? 0 : dutchReciprocalSum / dutchQueries,
            DeepExcerptContainsFact: deepExcerptHit,
            Misses: misses,
            NodeCount: index.NodeCount);
    }

    public static LibraryStore BuildEvalLibrary(string root)
    {
        var store = new LibraryStore(root);
        var project = store.CreateProject("Eval");
        foreach (var doc in GeometricMemoryEvalSet.Documents)
        {
            store.AddMarkdownItem(project.Id, doc.Title, doc.Markdown, LibraryItemKind.Source);
        }

        return store;
    }

    public static BaselineDiagnostics Diagnose(LibraryStore store, GeometricMemoryStore memory)
    {
        var index = memory.Load();
        int onUnitCircle = index.Nodes.Count(n =>
        {
            double r = Math.Sqrt((n.X * n.X) + (n.Y * n.Y));
            return Math.Abs(r - 1.0) < 1e-6;
        });

        GeometricMemoryNode? NodeByTitle(string title) =>
            index.Nodes.FirstOrDefault(n => n.Title == title);

        double PairScore(string titleA, string titleB)
        {
            var a = NodeByTitle(titleA);
            var b = NodeByTitle(titleB);
            if (a is null || b is null)
            {
                return double.NaN;
            }

            return GeometricMemoryMath.Cosine(
                GeometricMemoryMath.Weight(a.Tf, index.Idf),
                GeometricMemoryMath.Weight(b.Tf, index.Idf));
        }

        var poetry = NodeByTitle("Avond op de gracht");
        var stamppot = NodeByTitle("Stamppot koken");
        var sourdough = NodeByTitle("Sourdough starter");
        var cycling = NodeByTitle("Racing bicycle");

        // A long English query that happens to contain a title word from an unrelated node.
        string longQuery =
            "This research document discusses lithium iron phosphate batteries and pack design. " +
            "It never asks about bread, yet the word starter appears in a sentence about a jump starter kit. " +
            new string('x', 200);

        var incidental = memory.Query(store, longQuery, maxCharacters: 8_000, topK: 10);
        int boosted = incidental.Hits.Count(h =>
            string.Equals(h.Node.Title, "Sourdough starter", StringComparison.Ordinal));

        var cafe = NodeByTitle("Café in Utrecht");
        bool cafeKeptDiacritic = cafe is not null &&
            cafe.Tf.Keys.Any(k => k.Contains("cafe", StringComparison.OrdinalIgnoreCase));
        bool cafeHasCafeToken = cafe is not null && cafe.Tf.ContainsKey("caf");

        var shopA = NodeByTitle("Webwinkel productpagina");
        var shopB = NodeByTitle("Andere webwinkelpagina");

        var sw = Stopwatch.StartNew();
        memory.Query(store, "lithium iron phosphate", maxCharacters: 8_000);
        sw.Stop();

        return new BaselineDiagnostics(
            NodeCount: index.NodeCount,
            NodesOnUnitCircle: onUnitCircle,
            DutchUnrelatedPoetryVsStamppot: PairScore("Avond op de gracht", "Stamppot koken"),
            DutchGrammarHeavyUnrelated: PairScore("Fietsen in de regen", "Belastingaangifte"),
            DutchRelatedWarmtepompVsIsolatie: PairScore("Warmtepomp in huis", "Isolatie en warmtepomp"),
            EnglishRelatedLfpVsPack: PairScore("LFP battery chemistry", "LFP pack notes"),
            EnglishUnrelatedSourdoughVsCycling: PairScore("Sourdough starter", "Racing bicycle"),
            ShopBoilerplatePair: PairScore("Webwinkel productpagina", "Andere webwinkelpagina"),
            TitleBoostHitsOnIncidentalQuery: boosted,
            CafeTermFrequencyKeys: cafe?.Tf.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray() ?? [],
            CafeKeptDiacriticToken: cafeKeptDiacritic,
            CafeSplitToCaf: cafeHasCafeToken,
            ShopConcepts: shopA?.Concepts.ToArray() ?? [],
            PoetryConcepts: poetry?.Concepts.ToArray() ?? [],
            StamppotIsNeighborOfSourdough: stamppot?.Neighbors.Any(n => n.NodeId == sourdough?.Id) == true,
            WarmQueryMilliseconds: sw.Elapsed.TotalMilliseconds);
    }
}

internal sealed record RetrievalEvalResult(
    int DocumentCount,
    int QueryCount,
    double RecallAt5,
    double MeanReciprocalRank,
    int DutchQueryCount,
    double DutchRecallAt5,
    double DutchMeanReciprocalRank,
    bool DeepExcerptContainsFact,
    IReadOnlyList<string> Misses,
    int NodeCount);

internal sealed record BaselineDiagnostics(
    int NodeCount,
    int NodesOnUnitCircle,
    double DutchUnrelatedPoetryVsStamppot,
    double DutchGrammarHeavyUnrelated,
    double DutchRelatedWarmtepompVsIsolatie,
    double EnglishRelatedLfpVsPack,
    double EnglishUnrelatedSourdoughVsCycling,
    double ShopBoilerplatePair,
    int TitleBoostHitsOnIncidentalQuery,
    IReadOnlyList<string> CafeTermFrequencyKeys,
    bool CafeKeptDiacriticToken,
    bool CafeSplitToCaf,
    IReadOnlyList<string> ShopConcepts,
    IReadOnlyList<string> PoetryConcepts,
    bool StamppotIsNeighborOfSourdough,
    double WarmQueryMilliseconds);
