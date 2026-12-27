using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless article search against the Directory of Open Access Journals.
/// </summary>
public sealed class DoajSearchClient : IWebSearchProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public DoajSearchClient(HttpClient? httpClient = null)
    {
        if (httpClient is null)
        {
            _http = ScholarlySearch.SharedClient;
            _ownsClient = false;
        }
        else
        {
            _http = httpClient;
            _ownsClient = false;
        }
    }

    public string Name => "DOAJ";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        string cleaned = ScholarlySearch.SanitizeQuery(query);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return Array.Empty<WebSearchHit>();
        }

        int count = Math.Clamp(maxResults, 1, 20);
        string url =
            "https://doaj.org/api/v4/search/articles/" +
            Uri.EscapeDataString(cleaned) +
            "?pageSize=" + count;

        string body = await ScholarlySearch.GetAsync(_http, url, Name, cancellationToken);
        return ParseJson(body);
    }

    public static IReadOnlyList<WebSearchHit> ParseJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("bibjson", out JsonElement bib) || bib.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string title = ScholarlySearch.ReadString(bib, "title") ?? string.Empty;
            string url = PickUrl(item, bib);
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string journal = string.Empty;
            string year = ScholarlySearch.ReadString(bib, "year") ?? string.Empty;
            if (bib.TryGetProperty("journal", out JsonElement journalEl) && journalEl.ValueKind == JsonValueKind.Object)
            {
                journal = ScholarlySearch.ReadString(journalEl, "title") ?? string.Empty;
            }

            string snippet = ScholarlySearch.JoinSnippet(
                year,
                journal,
                ScholarlySearch.StripMarkup(ScholarlySearch.ReadString(bib, "abstract")));
            hits.Add(new WebSearchHit(title.Trim(), url, snippet, "DOAJ"));
        }

        return hits;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }

    private static string PickUrl(JsonElement item, JsonElement bib)
    {
        if (bib.TryGetProperty("link", out JsonElement links) && links.ValueKind == JsonValueKind.Array)
        {
            string? fulltext = null;
            string? any = null;
            foreach (JsonElement link in links.EnumerateArray())
            {
                string href = ScholarlySearch.ReadString(link, "url") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(href))
                {
                    continue;
                }

                any ??= href;
                string type = ScholarlySearch.ReadString(link, "type") ?? string.Empty;
                if (type.Equals("fulltext", StringComparison.OrdinalIgnoreCase))
                {
                    fulltext = href;
                    break;
                }
            }

            if (!string.IsNullOrWhiteSpace(fulltext))
            {
                return fulltext.Trim();
            }

            if (!string.IsNullOrWhiteSpace(any))
            {
                return any.Trim();
            }
        }

        if (bib.TryGetProperty("identifier", out JsonElement ids) && ids.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement id in ids.EnumerateArray())
            {
                string type = ScholarlySearch.ReadString(id, "type") ?? string.Empty;
                if (type.Equals("doi", StringComparison.OrdinalIgnoreCase))
                {
                    string doiUrl = ScholarlySearch.DoiUrl(ScholarlySearch.ReadString(id, "id"));
                    if (!string.IsNullOrWhiteSpace(doiUrl))
                    {
                        return doiUrl;
                    }
                }
            }
        }

        string articleId = ScholarlySearch.ReadString(item, "id") ?? string.Empty;
        return string.IsNullOrWhiteSpace(articleId)
            ? string.Empty
            : "https://doaj.org/article/" + articleId.Trim();
    }
}
