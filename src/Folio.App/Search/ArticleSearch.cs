namespace Folio.App.Search;

/// <summary>
/// Scholarly article indexes used by Search links and the Articles provider.
/// </summary>
public static class ArticleSearch
{
    public static IReadOnlyList<IWebSearchProvider> CreateProviders(string openAlexKey = "") =>
    [
        new DoajSearchClient(),
        new OpenAlexSearchClient(openAlexKey),
        new CrossrefSearchClient(),
        new PubMedSearchClient(),
        new EuropePmcSearchClient(),
        new ArxivSearchClient(),
    ];

    /// <summary>
    /// Takes hits round-robin so one index cannot fill the whole result list.
    /// </summary>
    public static IReadOnlyList<WebSearchHit> Interleave(
        IReadOnlyList<IReadOnlyList<WebSearchHit>> batches,
        int maxResults)
    {
        int cap = Math.Max(1, maxResults);
        var merged = new List<WebSearchHit>();
        int index = 0;
        bool any = true;
        while (any && merged.Count < cap)
        {
            any = false;
            foreach (IReadOnlyList<WebSearchHit> batch in batches)
            {
                if (index < batch.Count)
                {
                    any = true;
                    merged.Add(batch[index]);
                    if (merged.Count >= cap)
                    {
                        break;
                    }
                }
            }

            index++;
        }

        return WebSearchService.MergeDedupe(merged);
    }
}
