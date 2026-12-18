using System.Text;

namespace Folio.App.Search;

public sealed class WebSearchService
{
    private readonly AppSettings _settings;

    public WebSearchService(AppSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public static IReadOnlyList<string> ParseQueries(string? raw, int maxQueries = 3)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Array.Empty<string>();
        }

        return raw
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(q => !string.IsNullOrWhiteSpace(q))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(maxQueries, 1, 5))
            .ToList();
    }

    public async Task<WebSearchResult> SearchAsync(
        WebSearchProviderKind provider,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery = 5,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var hits = new List<WebSearchHit>();

        if (queries.Count == 0)
        {
            return new WebSearchResult(
                Array.Empty<WebSearchHit>(),
                string.Empty,
                "No search queries.",
                warnings);
        }

        IReadOnlyList<IWebSearchProvider> providers = CreateProviders(provider, warnings);
        if (providers.Count == 0)
        {
            return new WebSearchResult(
                Array.Empty<WebSearchHit>(),
                string.Empty,
                "Web search skipped (no usable API keys).",
                warnings);
        }

        foreach (string query in queries)
        {
            foreach (IWebSearchProvider p in providers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    IReadOnlyList<WebSearchHit> batch =
                        await p.SearchAsync(query, maxResultsPerQuery, cancellationToken);
                    hits.AddRange(batch);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    warnings.Add($"{p.Name}: {ex.Message}");
                }
            }
        }

        IReadOnlyList<WebSearchHit> merged = MergeDedupe(hits);
        string markdown = FormatMarkdown(queries, merged);
        string status = merged.Count == 0
            ? "Web search returned no results."
            : $"Web search: {merged.Count} result(s) from {string.Join("+", providers.Select(p => p.Name))}.";

        if (warnings.Count > 0)
        {
            status += " Some providers reported errors.";
        }

        return new WebSearchResult(merged, markdown, status, warnings);
    }

    public static string FormatMarkdown(IReadOnlyList<string> queries, IReadOnlyList<WebSearchHit> hits)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Queries:");
        foreach (string q in queries)
        {
            sb.AppendLine($"- {q}");
        }

        sb.AppendLine();
        if (hits.Count == 0)
        {
            sb.AppendLine("(no results)");
            return sb.ToString().TrimEnd();
        }

        int i = 1;
        foreach (WebSearchHit hit in hits)
        {
            sb.AppendLine($"{i}. **{EscapeMd(hit.Title)}** ({hit.Provider})");
            if (!string.IsNullOrWhiteSpace(hit.Url))
            {
                sb.AppendLine($"   - URL: {hit.Url}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Snippet))
            {
                sb.AppendLine($"   - {hit.Snippet.Trim()}");
            }

            sb.AppendLine();
            i++;
        }

        return sb.ToString().TrimEnd();
    }

    public static IReadOnlyList<WebSearchHit> MergeDedupe(IEnumerable<WebSearchHit> hits)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<WebSearchHit>();
        foreach (WebSearchHit hit in hits)
        {
            string key = !string.IsNullOrWhiteSpace(hit.Url) ? hit.Url.Trim() : hit.Title.Trim();
            if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
            {
                continue;
            }

            merged.Add(hit);
        }

        return merged;
    }

    private IReadOnlyList<IWebSearchProvider> CreateProviders(
        WebSearchProviderKind kind,
        List<string> warnings)
    {
        var list = new List<IWebSearchProvider>();
        bool wantTavily = kind is WebSearchProviderKind.Tavily or WebSearchProviderKind.Both;
        bool wantBrave = kind is WebSearchProviderKind.Brave or WebSearchProviderKind.Both;

        if (wantTavily)
        {
            string key = _settings.GetTavilyApiKey();
            if (string.IsNullOrWhiteSpace(key))
            {
                warnings.Add("Tavily key missing.");
            }
            else
            {
                list.Add(new TavilySearchClient(key));
            }
        }

        if (wantBrave)
        {
            string key = _settings.GetBraveApiKey();
            if (string.IsNullOrWhiteSpace(key))
            {
                warnings.Add("Brave key missing.");
            }
            else
            {
                list.Add(new BraveSearchClient(key));
            }
        }

        return list;
    }

    private static string EscapeMd(string text) =>
        (text ?? string.Empty).Replace("|", "\\|", StringComparison.Ordinal);
}
