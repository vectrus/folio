using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Local term-space geometry: TF-IDF vectors, cosine proximity, and a
/// deterministic 2D projection. No embedding API is required.
/// </summary>
public static class GeometricMemoryMath
{
    public const int MaxTermsPerNode = 80;
    public const int MaxConcepts = 8;
    public const double MinQuerySimilarity = 0.08;

    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "that", "with", "this", "from", "are", "was", "were",
        "been", "have", "has", "had", "not", "but", "you", "your", "our", "their",
        "they", "them", "its", "into", "about", "than", "then", "also", "can",
        "will", "would", "could", "should", "may", "might", "shall", "onto",
        "over", "under", "between", "after", "before", "while", "where", "when",
        "what", "which", "who", "whom", "whose", "why", "how", "all", "any",
        "each", "few", "more", "most", "other", "some", "such", "only", "own",
        "same", "too", "very", "just", "because", "until", "although", "though",
        "these", "those", "there", "here", "out", "off", "per", "via", "using",
        "used", "use", "one", "two", "new", "now", "get", "got", "make", "made",
        "like", "need", "needs", "based", "including", "include", "includes",
        "markdown", "document", "notes", "note", "section", "item", "items",
    };

    private static readonly Regex TokenRegex = new(@"[a-z0-9][a-z0-9\-]{1,}", RegexOptions.Compiled);

    public static Dictionary<string, double> BuildTermFrequency(string? markdown, string? title = null)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        AddTokens(counts, title, weight: 2.4);

        if (!string.IsNullOrWhiteSpace(markdown))
        {
            foreach (string rawLine in markdown.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                double weight = line.StartsWith('#') ? 2.2 : 1.0;
                AddTokens(counts, line, weight);
            }
        }

        double total = counts.Values.Sum();
        if (total <= 0)
        {
            return counts;
        }

        var tf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in counts.OrderByDescending(p => p.Value).Take(MaxTermsPerNode))
        {
            tf[pair.Key] = pair.Value / total;
        }

        return tf;
    }

    public static List<string> TopConcepts(IReadOnlyDictionary<string, double> tf, int max = MaxConcepts)
    {
        return tf
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(Math.Max(1, max))
            .Select(p => p.Key)
            .ToList();
    }

    public static Dictionary<string, double> ComputeIdf(IReadOnlyList<GeometricMemoryNode> nodes)
    {
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            foreach (string term in node.Tf.Keys)
            {
                df[term] = df.TryGetValue(term, out int n) ? n + 1 : 1;
            }
        }

        int nDocs = Math.Max(1, nodes.Count);
        var idf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in df)
        {
            idf[pair.Key] = Math.Log((nDocs + 1.0) / (pair.Value + 1.0)) + 1.0;
        }

        return idf;
    }

    public static Dictionary<string, double> Weight(
        IReadOnlyDictionary<string, double> tf,
        IReadOnlyDictionary<string, double> idf)
    {
        var weighted = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in tf)
        {
            double idfValue = idf.TryGetValue(pair.Key, out double value) ? value : 1.0;
            weighted[pair.Key] = pair.Value * idfValue;
        }

        return weighted;
    }

    public static double Cosine(
        IReadOnlyDictionary<string, double> a,
        IReadOnlyDictionary<string, double> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        IReadOnlyDictionary<string, double> smaller = a.Count <= b.Count ? a : b;
        IReadOnlyDictionary<string, double> larger = ReferenceEquals(smaller, a) ? b : a;

        double dot = 0;
        foreach (var pair in smaller)
        {
            if (larger.TryGetValue(pair.Key, out double other))
            {
                dot += pair.Value * other;
            }
        }

        double na = Norm(a);
        double nb = Norm(b);
        if (na <= 0 || nb <= 0)
        {
            return 0;
        }

        return Math.Clamp(dot / (na * nb), 0, 1);
    }

    public static (double X, double Y) Project2D(IReadOnlyDictionary<string, double> weighted)
    {
        double x = 0;
        double y = 0;
        foreach (var pair in weighted)
        {
            int hash = StableHash(pair.Key);
            x += ((hash & 1) == 0 ? 1 : -1) * pair.Value;
            y += ((hash & 2) == 0 ? 1 : -1) * pair.Value;
        }

        double norm = Math.Sqrt((x * x) + (y * y));
        if (norm <= 1e-12)
        {
            return (0, 0);
        }

        return (x / norm, y / norm);
    }

    public static string MakeExcerpt(string? markdown, int maxChars = 420)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        string text = Regex.Replace(markdown.Replace("\r\n", "\n"), @"[ \t]+", " ").Trim();
        if (text.Length <= maxChars)
        {
            return text;
        }

        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    public static string NodeId(string projectId, string itemId) =>
        $"{projectId}/{itemId}";

    private static void AddTokens(Dictionary<string, double> counts, string? text, double weight)
    {
        if (string.IsNullOrWhiteSpace(text) || weight <= 0)
        {
            return;
        }

        foreach (Match match in TokenRegex.Matches(text.ToLowerInvariant()))
        {
            string token = match.Value.Trim('-');
            if (token.Length < 3 || Stopwords.Contains(token) || token.All(char.IsDigit))
            {
                continue;
            }

            counts[token] = counts.TryGetValue(token, out double n) ? n + weight : weight;
        }
    }

    private static double Norm(IReadOnlyDictionary<string, double> vector)
    {
        double sum = 0;
        foreach (double value in vector.Values)
        {
            sum += value * value;
        }

        return Math.Sqrt(sum);
    }

    private static int StableHash(string value)
    {
        unchecked
        {
            int hash = 23;
            foreach (char c in value)
            {
                hash = (hash * 31) + c;
            }

            return hash;
        }
    }
}
