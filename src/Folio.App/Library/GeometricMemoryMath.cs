using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Local term-space geometry: TF-IDF vectors, cosine proximity, and a
/// deterministic 2D projection. No embedding API is required.
/// Skill routing keeps the original ASCII tokenizer through
/// <see cref="BuildTermFrequency"/>.
/// </summary>
public static class GeometricMemoryMath
{
    public const int MaxTermsPerNode = 80;
    public const int MaxConcepts = 8;
    public const double MinQuerySimilarity = 0.03;
    public const int MemoryTextVersion = 2;
    public const double RareMentionIdf = 2.6;
    private const double BoilerplateWeight = 0.18;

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

    /// <summary>
    /// Dutch function words. Applied together with <see cref="Stopwords"/>.
    /// Words that are ordinary English content words are left out on purpose.
    /// </summary>
    private static readonly HashSet<string> DutchStopwords = new(StringComparer.Ordinal)
    {
        "de", "het", "een", "van", "en", "ik", "je", "jij", "hij", "zij", "wij",
        "we", "ze", "hun", "hem", "haar", "ons", "onze", "mijn", "jouw", "uw",
        "die", "dat", "dit", "deze", "er", "hier", "daar", "waar", "wat", "wie",
        "hoe", "niet", "geen", "wel", "ook", "nog", "al", "reeds", "maar", "want",
        "dus", "toch", "omdat", "als", "dan", "toen", "tot", "bij", "naar", "uit",
        "voor", "door", "over", "onder", "tussen", "tegen", "zonder", "tijdens",
        "na", "om", "te", "ten", "ter", "der", "den", "des", "eenmaal",
        "zijn", "ben", "bent", "was", "waren", "is", "wordt", "worden", "werd",
        "heeft", "hebben", "had", "hadden", "kan", "kunnen", "kon", "zal", "zou",
        "moet", "moeten", "mag", "mogen", "wil", "willen", "worden",
        "of", "noch", "doch", "doch", "zelf", "zich", "elkaar", "iemand",
        "iets", "niets", "alles", "veel", "weinig", "meer", "meest", "minder",
        "zo", "zulke", "zulk", "zoals", "reeds", "weer", "eens", "even",
        "ja", "nee", "reeds", "bijna", "heel", "erg", "welke", "welk",
        "werd", "geworden", "geweest", "heb", "hebt", "bent",
        "aan", "bij", "met", "op", "in", "tot", "af", "toe",
        "dit", "die", "dat", "dergelijke", "zulks",
        "omdat", "doordat", "zodat", "hoewel", "tenzij", "terwijl",
        "reeds", "pas", "steeds", "altijd", "nooit", "soms", "vaak",
        "hierdoor", "daardoor", "daarom", "daarna", "daarbij", "daarvoor",
        "ervan", "erin", "erop", "ermee", "ernaar",
        "u", "men", "elk", "elke", "ieder", "iedere", "alle", "beide",
        "ander", "andere", "anders", "eerst", "tweede", "laatste",
        "kun", "kunt", "zult", "zouden", "moest", "moesten",
        "geweest", "word", "wordt",
    };

    private static readonly HashSet<string> MemoryStopwords = BuildMemoryStopwords();

    private static readonly HashSet<string> Boilerplate = new(StringComparer.Ordinal)
    {
        "winkelwagen", "toevoegen", "bestellen", "afrekenen", "inloggen",
        "klantenservice", "verzending", "bezorging", "retourneren", "account",
        "aanbieding", "gerelateerde", "sorteren", "checkout", "wishlist",
        "cookie", "cookies", "privacy", "voorwaarden", "newsletter",
        "subscribe", "signup", "login", "cart",
    };

    private static readonly Regex TokenRegex = new(@"[a-z0-9][a-z0-9\-]{1,}", RegexOptions.Compiled);
    private static readonly Regex MemoryTokenRegex = new(
        @"[\p{L}\p{N}][\p{L}\p{N}\-]{1,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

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

        return NormalizeAndTrim(counts, MaxTermsPerNode);
    }

    public static Dictionary<string, double> BuildMemoryTermFrequency(string? markdown, string? title = null) =>
        BuildMemoryTermFrequency(markdown, title, out _);

    internal static Dictionary<string, double> BuildMemoryTermFrequency(
        string? markdown,
        string? title,
        out double total)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        AddMemoryTokens(counts, title, weight: 2.4);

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
                AddMemoryTokens(counts, line, weight);
            }
        }

        total = counts.Values.Sum();
        return NormalizeCounts(counts);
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

    public static List<string> TopConceptsByTfIdf(
        IReadOnlyDictionary<string, double> tf,
        IReadOnlyDictionary<string, double> idf,
        int max = MaxConcepts)
    {
        return tf
            .Select(p => (p.Key, Score: p.Value * IdfOf(idf, p.Key)))
            .OrderByDescending(p => p.Score)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(Math.Max(1, max))
            .Select(p => p.Key)
            .ToList();
    }

    public static Dictionary<string, double> SelectTopTermsByTfIdf(
        IReadOnlyDictionary<string, double> tf,
        IReadOnlyDictionary<string, double> idf,
        int max = MaxTermsPerNode)
    {
        var selected = tf
            .Select(p => (p.Key, Tf: p.Value, Score: p.Value * IdfOf(idf, p.Key)))
            .OrderByDescending(p => p.Score)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(Math.Max(1, max))
            .ToList();

        var trimmed = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var item in selected)
        {
            trimmed[item.Key] = item.Tf;
        }

        return trimmed;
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

    public static Dictionary<string, double> ComputeIdf(
        IEnumerable<IReadOnlyDictionary<string, double>> documents)
    {
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        int nDocs = 0;
        foreach (var tf in documents)
        {
            nDocs++;
            foreach (string term in tf.Keys)
            {
                df[term] = df.TryGetValue(term, out int n) ? n + 1 : 1;
            }
        }

        nDocs = Math.Max(1, nDocs);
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
            weighted[pair.Key] = pair.Value * IdfOf(idf, pair.Key);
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

    public static string FoldForMatch(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string formD = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (char c in formD)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static bool ContainsWholePhrase(string? haystack, string? phrase)
    {
        string foldedHay = FoldForMatch(haystack);
        string foldedPhrase = FoldForMatch(phrase).Trim();
        if (foldedHay.Length == 0 || foldedPhrase.Length == 0)
        {
            return false;
        }

        int index = 0;
        while (index < foldedHay.Length)
        {
            int found = foldedHay.IndexOf(foldedPhrase, index, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            bool leftOk = found == 0 || !IsTokenChar(foldedHay[found - 1]);
            int end = found + foldedPhrase.Length;
            bool rightOk = end >= foldedHay.Length || !IsTokenChar(foldedHay[end]);
            if (leftOk && rightOk)
            {
                return true;
            }

            index = found + 1;
        }

        return false;
    }

    public static IReadOnlyList<string> MemoryTitleTerms(string? title)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        AddMemoryTokens(counts, title, 1.0);
        return counts.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    private static HashSet<string> BuildMemoryStopwords()
    {
        var set = new HashSet<string>(Stopwords, StringComparer.Ordinal);
        foreach (string word in DutchStopwords)
        {
            set.Add(word);
        }

        return set;
    }

    private static Dictionary<string, double> NormalizeAndTrim(Dictionary<string, double> counts, int maxTerms)
    {
        double total = counts.Values.Sum();
        if (total <= 0)
        {
            return counts;
        }

        var tf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in counts.OrderByDescending(p => p.Value).Take(maxTerms))
        {
            tf[pair.Key] = pair.Value / total;
        }

        return tf;
    }

    private static Dictionary<string, double> NormalizeCounts(Dictionary<string, double> counts)
    {
        double total = counts.Values.Sum();
        if (total <= 0)
        {
            return counts;
        }

        var tf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in counts)
        {
            tf[pair.Key] = pair.Value / total;
        }

        return tf;
    }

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

    private static void AddMemoryTokens(Dictionary<string, double> counts, string? text, double weight)
    {
        if (string.IsNullOrWhiteSpace(text) || weight <= 0)
        {
            return;
        }

        string folded = FoldForMatch(text);
        foreach (Match match in MemoryTokenRegex.Matches(folded))
        {
            string token = match.Value.Trim('-');
            if (token.Length < 3 || MemoryStopwords.Contains(token) || token.All(char.IsDigit))
            {
                continue;
            }

            double tokenWeight = Boilerplate.Contains(token) ? weight * BoilerplateWeight : weight;
            counts[token] = counts.TryGetValue(token, out double n) ? n + tokenWeight : tokenWeight;
        }
    }

    /// <summary>How much of a text is web-shop and menu words, and how many different ones.</summary>
    internal static (double Share, int Distinct) BoilerplateShare(string? markdown)
    {
        int all = 0;
        int boilerplate = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in MemoryTokenRegex.Matches(FoldForMatch(markdown)))
        {
            string token = match.Value.Trim('-');
            if (token.Length < 3 || MemoryStopwords.Contains(token) || token.All(char.IsDigit))
            {
                continue;
            }

            all++;
            if (Boilerplate.Contains(token))
            {
                boilerplate++;
                distinct.Add(token);
            }
        }

        return (all == 0 ? 0 : boilerplate / (double)all, distinct.Count);
    }

    private static double IdfOf(IReadOnlyDictionary<string, double> idf, string term) =>
        idf.TryGetValue(term, out double value) ? value : 1.0;

    private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c);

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
