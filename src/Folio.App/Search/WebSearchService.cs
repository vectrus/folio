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

    /// <summary>
    /// Searches with the chosen keyed provider(s). When a query gets no hits (key missing,
    /// rate limit, outage, empty result), falls back to the other keyed provider and then
    /// to keyless providers (DuckDuckGo, Wikipedia) so a search still happens.
    /// </summary>
    public async Task<WebSearchResult> SearchAsync(
        WebSearchProviderKind provider,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery = 5,
        CancellationToken cancellationToken = default,
        bool allowFallback = true)
    {
        var warnings = new List<string>();
        IReadOnlyList<IWebSearchProvider> primary = CreateProviders(provider, warnings);

        var fallbacks = new List<IWebSearchProvider>();
        if (allowFallback)
        {
            // The keyed provider that was not chosen is the first fallback.
            WebSearchProviderKind other = provider switch
            {
                WebSearchProviderKind.Tavily => WebSearchProviderKind.Brave,
                WebSearchProviderKind.Brave => WebSearchProviderKind.Tavily,
                _ => WebSearchProviderKind.Both,
            };

            if (other != WebSearchProviderKind.Both)
            {
                fallbacks.AddRange(CreateProviders(other, new List<string>()));
            }

            fallbacks.Add(new DuckDuckGoSearchClient());
            fallbacks.Add(new WikipediaSearchClient());
        }

        try
        {
            return await SearchWithProvidersAsync(
                primary,
                fallbacks,
                queries,
                maxResultsPerQuery,
                warnings,
                cancellationToken);
        }
        finally
        {
            foreach (IDisposable d in primary.Concat(fallbacks).OfType<IDisposable>())
            {
                d.Dispose();
            }
        }
    }

    /// <summary>
    /// Core search loop, separated so it can be tested with fake providers.
    /// Every primary provider is queried for each query; fallbacks run in order only
    /// when the primaries produced nothing, stopping at the first fallback with hits.
    /// </summary>
    public static async Task<WebSearchResult> SearchWithProvidersAsync(
        IReadOnlyList<IWebSearchProvider> primary,
        IReadOnlyList<IWebSearchProvider> fallbacks,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery,
        List<string>? warnings = null,
        CancellationToken cancellationToken = default)
    {
        warnings ??= new List<string>();
        var hits = new List<WebSearchHit>();

        if (queries.Count == 0)
        {
            return new WebSearchResult(
                Array.Empty<WebSearchHit>(),
                string.Empty,
                "No search queries.",
                warnings);
        }

        if (primary.Count == 0 && fallbacks.Count == 0)
        {
            return new WebSearchResult(
                Array.Empty<WebSearchHit>(),
                string.Empty,
                "Web search skipped (no usable providers).",
                warnings);
        }

        var used = new List<string>();
        foreach (string query in queries)
        {
            int before = hits.Count;
            foreach (IWebSearchProvider p in primary)
            {
                await TryProviderAsync(p, query, maxResultsPerQuery, hits, used, warnings, cancellationToken);
            }

            if (hits.Count > before)
            {
                continue;
            }

            foreach (IWebSearchProvider p in fallbacks)
            {
                int beforeFallback = hits.Count;
                await TryProviderAsync(p, query, maxResultsPerQuery, hits, used, warnings, cancellationToken);
                if (hits.Count > beforeFallback)
                {
                    warnings.Add($"Fell back to {p.Name} for \"{Shorten(query)}\".");
                    break;
                }
            }
        }

        IReadOnlyList<WebSearchHit> merged = MergeDedupe(hits);
        string markdown = FormatMarkdown(queries, merged);
        string status = merged.Count == 0
            ? "Web search returned no results."
            : $"Web search: {merged.Count} result(s) from {string.Join("+", used.Distinct())}.";

        if (warnings.Count > 0)
        {
            status += " Some providers reported errors or were replaced by a fallback.";
        }

        return new WebSearchResult(merged, markdown, status, warnings);
    }

    private static async Task TryProviderAsync(
        IWebSearchProvider provider,
        string query,
        int maxResults,
        List<WebSearchHit> hits,
        List<string> used,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            IReadOnlyList<WebSearchHit> batch = await provider.SearchAsync(query, maxResults, cancellationToken);
            if (batch.Count > 0)
            {
                hits.AddRange(batch);
                used.Add(provider.Name);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            warnings.Add($"{provider.Name}: {ex.Message}");
        }
    }

    private static string Shorten(string text) =>
        text.Length <= 50 ? text : text[..50] + "…";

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
