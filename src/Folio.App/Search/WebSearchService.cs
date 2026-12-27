using System.Text;
using System.Text.RegularExpressions;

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

    /// <summary>Searches the web, or reads books when the person chose those.</summary>
    /// <param name="onStatus">Hears which place Folio searches and what it downloads.</param>
    public Task<WebSearchResult> SearchWebOrBooksAsync(
        WebSearchProviderKind provider,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery,
        Action<string>? onStatus,
        CancellationToken cancellationToken) =>
        provider == WebSearchProviderKind.Books
            ? BookWebSearch.SearchAsync(queries, _settings.ClampMaxInputCharacters() / 4, onStatus, cancellationToken)
            : SearchAsync(provider, queries, maxResultsPerQuery, cancellationToken);

    /// <summary>
    /// Searches with the chosen keyed provider(s). When a query gets no hits (key missing,
    /// rate limit, outage, empty result), falls back to the other keyed provider and then
    /// to keyless providers (DuckDuckGo, Wikipedia) so a search still happens.
    /// <see cref="WebSearchProviderKind.Both"/> also queries scholarly article indexes.
    /// <see cref="WebSearchProviderKind.Articles"/> searches those indexes only.
    /// <see cref="WebSearchProviderKind.Books"/> gives no web results: the help in Blog post searches books itself
    /// after this, and other windows use <see cref="SearchWebOrBooksAsync"/>.
    /// </summary>
    public async Task<WebSearchResult> SearchAsync(
        WebSearchProviderKind provider,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery = 5,
        CancellationToken cancellationToken = default,
        bool allowFallback = true)
    {
        if (provider == WebSearchProviderKind.Books)
        {
            return new WebSearchResult([], string.Empty, string.Empty, []);
        }

        var warnings = new List<string>();
        bool articlesOnly = provider == WebSearchProviderKind.Articles;
        bool includeArticles = articlesOnly || provider == WebSearchProviderKind.Both;

        IReadOnlyList<IWebSearchProvider> primary = articlesOnly
            ? Array.Empty<IWebSearchProvider>()
            : CreateProviders(provider, warnings);

        var fallbacks = new List<IWebSearchProvider>();
        if (!articlesOnly && allowFallback)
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
            fallbacks.Add(new WikiquoteSearchClient());
        }

        IReadOnlyList<IWebSearchProvider> scholarly = includeArticles
            ? [.. ArticleSearch.CreateProviders(_settings.GetOpenAlexApiKey()),
                .. !articlesOnly && queries.Any(AsksForQuote) ? new IWebSearchProvider[] { new WikiquoteSearchClient() } : []]
            : Array.Empty<IWebSearchProvider>();

        try
        {
            if (queries.Count == 0)
            {
                return new WebSearchResult(
                    Array.Empty<WebSearchHit>(),
                    string.Empty,
                    "No search queries.",
                    warnings);
            }

            WebSearchResult web = articlesOnly
                ? new WebSearchResult(Array.Empty<WebSearchHit>(), string.Empty, string.Empty, warnings)
                : await SearchWithProvidersAsync(
                    primary,
                    fallbacks,
                    queries,
                    maxResultsPerQuery,
                    warnings,
                    cancellationToken);

            if (!includeArticles)
            {
                return web;
            }

            IReadOnlyList<WebSearchHit> articleHits = await SearchScholarlyAsync(
                scholarly,
                queries,
                maxResultsPerQuery,
                articlesOnly,
                warnings,
                cancellationToken);

            IReadOnlyList<WebSearchHit> merged = MergeDedupe(web.Hits.Concat(articleHits));
            string markdown = FormatMarkdown(queries, merged);
            string label = articlesOnly ? "Article search" : "Web search";
            string status = merged.Count == 0
                ? $"{label} returned no results."
                : $"{label}: {merged.Count} result(s) from {string.Join("+", merged.Select(h => h.Provider).Distinct())}.";

            if (warnings.Count > 0)
            {
                status += " Some providers reported errors or were replaced by a fallback.";
            }

            return new WebSearchResult(merged, markdown, status, warnings);
        }
        finally
        {
            foreach (IDisposable d in primary.Concat(fallbacks).Concat(scholarly).OfType<IDisposable>())
            {
                d.Dispose();
            }
        }
    }

    /// <summary>Wikiquote only helps when somebody looks for the origin of a quote.</summary>
    internal static bool AsksForQuote(string query) =>
        query.IndexOfAny(['"', '“', '”', '„', '«']) >= 0 ||
        Regex.IsMatch(query, @"\b(quotes?|quotation|citaat|citaten|uitspraak|who said|wie zei)\b", RegexOptions.IgnoreCase);

    private static async Task<IReadOnlyList<WebSearchHit>> SearchScholarlyAsync(
        IReadOnlyList<IWebSearchProvider> scholarly,
        IReadOnlyList<string> queries,
        int maxResultsPerQuery,
        bool articlesOnly,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var hits = new List<WebSearchHit>();
        int cap = articlesOnly
            ? Math.Clamp(maxResultsPerQuery * 2, 8, 16)
            : Math.Clamp(maxResultsPerQuery, 3, 8);

        foreach (string query in queries)
        {
            var batches = new List<IReadOnlyList<WebSearchHit>>();
            var tasks = scholarly.Select(provider => SearchOneScholarlyAsync(
                provider,
                query,
                maxResultsPerQuery,
                cancellationToken)).ToArray();
            (string Name, IReadOnlyList<WebSearchHit> Hits, string? Error)[] results =
                await Task.WhenAll(tasks);
            foreach (var result in results)
            {
                if (!string.IsNullOrWhiteSpace(result.Error))
                {
                    warnings.Add(result.Error);
                }

                batches.Add(result.Hits);
            }

            hits.AddRange(ArticleSearch.Interleave(batches, cap));
        }

        return hits;
    }

    private static async Task<(string Name, IReadOnlyList<WebSearchHit> Hits, string? Error)> SearchOneScholarlyAsync(
        IWebSearchProvider provider,
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<WebSearchHit> batch = await provider.SearchAsync(
                query,
                maxResults,
                cancellationToken);
            return (provider.Name, batch, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (provider.Name, Array.Empty<WebSearchHit>(), $"{provider.Name}: {ex.Message}");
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
            string key = CanonicalHitKey(hit);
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

    private static string CanonicalHitKey(WebSearchHit hit)
    {
        if (!string.IsNullOrWhiteSpace(hit.Url))
        {
            string url = hit.Url.Trim();
            int doiAt = url.IndexOf("doi.org/", StringComparison.OrdinalIgnoreCase);
            if (doiAt >= 0)
            {
                string doi = url[(doiAt + 8)..].Trim().Trim('/');
                if (!string.IsNullOrWhiteSpace(doi))
                {
                    return "https://doi.org/" + doi;
                }
            }

            return url;
        }

        return hit.Title.Trim();
    }

    private static string EscapeMd(string text) =>
        (text ?? string.Empty).Replace("|", "\\|", StringComparison.Ordinal);
}
