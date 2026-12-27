namespace Folio.App.Library;

/// <summary>
/// Decides which hits are worth prompt space. First: is any hit strong enough to answer at all? Then:
/// which others come close enough to the best one? Values were chosen in docs/MEMORY-BENCHMARKS.md.
/// </summary>
internal static class GeometricMemorySelection
{
    /// <summary>Share of the query's word weight that a strong hit contains.</summary>
    public const double StrongCoverage = 0.35;

    /// <summary>Long texts never cover much of a query, so this many different shared words also count as strong.</summary>
    public const int StrongTerms = 3;

    /// <summary>A hit below this share of the best score is left out.</summary>
    public const double ShareOfBest = 0.125;

    /// <summary>An item that does not match directly must be at least this close to one that does.</summary>
    public const double MinConnectedSimilarity = 0.15;

    /// <summary>Same text apart from a few words. Differences in numbers or words such as "not" are checked apart.</summary>
    public const double NearDuplicateScore = GeometricMemoryAnalyzer.NearDuplicateScore;

    public static bool IsStrong(
        IReadOnlyDictionary<string, double> queryTf,
        IReadOnlyDictionary<string, double> passageIdf,
        int passageCount,
        Func<string, bool> contains)
    {
        double unseen = Math.Log(passageCount + 1.0) + 1.0;
        double all = 0;
        double found = 0;
        int terms = 0;
        foreach (var pair in queryTf)
        {
            double weight = pair.Value * (passageIdf.TryGetValue(pair.Key, out double idf) ? idf : unseen);
            all += weight;
            if (contains(pair.Key))
            {
                found += weight;
                terms++;
            }
        }

        return terms >= StrongTerms || (all > 0 && found / all >= StrongCoverage);
    }

    /// <summary>Keeps hits in their order. Returns none when no hit is strong.</summary>
    public static List<T> DropWeak<T>(
        IReadOnlyList<T> hits,
        Func<T, double> score,
        Func<T, bool> strong,
        Func<T, bool> mentioned)
    {
        var anchors = hits.Where(h => mentioned(h) || strong(h)).ToHashSet();
        if (anchors.Count == 0)
        {
            return [];
        }

        double best = anchors.Max(score);
        return hits
            .Where(h => mentioned(h) ||
                        (score(h) >= ShareOfBest * best && (anchors.Contains(h) || score(h) <= best)))
            .ToList();
    }
}
