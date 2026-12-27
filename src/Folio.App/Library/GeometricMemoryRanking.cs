namespace Folio.App.Library;

/// <summary>
/// BM25 passage score as a share of the best score the query could reach, so it stays between 0 and 1
/// and can be combined with cosine similarity. Used for queries only: map edges, neighbours, and skill
/// routing keep plain cosine.
/// </summary>
internal sealed class GeometricMemoryRanking
{
    public const double K1 = 1.2;
    public const double B = 0.75;

    /// <summary>Weight of BM25 in the combined score; the rest is cosine. Chosen in docs/MEMORY-BENCHMARKS.md.</summary>
    public const double Bm25Share = 0.5;

    private readonly Dictionary<string, double> _queryWeights = new(StringComparer.Ordinal);
    private readonly double _best;
    private readonly double _averageTerms;

    public GeometricMemoryRanking(
        IReadOnlyDictionary<string, double> queryTf,
        IReadOnlyDictionary<string, double> passageIdf,
        IReadOnlyList<GeometricMemoryPassage> passages)
    {
        int count = Math.Max(1, passages.Count);
        _averageTerms = Math.Max(1, passages.Count == 0 ? 1 : passages.Average(p => p.TermTotal));
        foreach (var pair in queryTf)
        {
            // PassageIdf holds ln((N + 1) / (df + 1)) + 1, so the document frequency can be read back.
            double df = passageIdf.TryGetValue(pair.Key, out double idf)
                ? Math.Max(0, ((count + 1.0) / Math.Exp(idf - 1.0)) - 1.0)
                : 0;
            double weight = pair.Value * Math.Log(1 + ((count - df + 0.5) / (df + 0.5)));
            _queryWeights[pair.Key] = weight;

            // A word that occurs nowhere still counts here, so a query memory cannot answer scores low.
            _best += weight * (K1 + 1);
        }
    }

    public double Score(GeometricMemoryPassage passage)
    {
        if (_best <= 0 || passage.TermTotal <= 0)
        {
            return 0;
        }

        double norm = K1 * (1 - B + (B * passage.TermTotal / _averageTerms));
        double sum = 0;
        foreach (var pair in _queryWeights)
        {
            if (passage.Tf.TryGetValue(pair.Key, out double tf))
            {
                double occurrences = tf * passage.TermTotal;
                sum += pair.Value * occurrences * (K1 + 1) / (occurrences + norm);
            }
        }

        return Math.Clamp(sum / _best, 0, 1);
    }

    public static double Combine(double cosine, double bm25) =>
        (Bm25Share * bm25) + ((1 - Bm25Share) * cosine);
}
