using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless life-science article search against Europe PMC.
/// </summary>
public sealed class EuropePmcSearchClient : IWebSearchProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public EuropePmcSearchClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ScholarlySearch.SharedClient;
        _ownsClient = false;
    }

    public string Name => "Europe PMC";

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
            "https://www.ebi.ac.uk/europepmc/webservices/rest/search?query=" +
            Uri.EscapeDataString(cleaned) +
            "&format=json&resultType=core&pageSize=" + count;

        string body = await ScholarlySearch.GetAsync(_http, url, Name, cancellationToken);
        return ParseJson(body);
    }

    public static IReadOnlyList<WebSearchHit> ParseJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("resultList", out JsonElement list) ||
            !list.TryGetProperty("result", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in results.EnumerateArray())
        {
            string title = ScholarlySearch.StripMarkup(ScholarlySearch.ReadString(item, "title"));
            string url = PickUrl(item);
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string snippet = ScholarlySearch.JoinSnippet(
                ScholarlySearch.ReadString(item, "pubYear"),
                ScholarlySearch.ReadString(item, "journalTitle"),
                ScholarlySearch.StripMarkup(ScholarlySearch.ReadString(item, "abstractText")));
            hits.Add(new WebSearchHit(title, url, snippet, "Europe PMC"));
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

    private static string PickUrl(JsonElement item)
    {
        string doi = ScholarlySearch.DoiUrl(ScholarlySearch.ReadString(item, "doi"));
        if (!string.IsNullOrWhiteSpace(doi))
        {
            return doi;
        }

        string pmcid = ScholarlySearch.ReadString(item, "pmcid") ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(pmcid))
        {
            return "https://europepmc.org/article/PMC/" + pmcid.Trim();
        }

        string source = ScholarlySearch.ReadString(item, "source") ?? "MED";
        string id = ScholarlySearch.FirstNonEmpty(
            ScholarlySearch.ReadString(item, "pmid"),
            ScholarlySearch.ReadString(item, "id"));
        return string.IsNullOrWhiteSpace(id)
            ? string.Empty
            : "https://europepmc.org/article/" + source.Trim() + "/" + id.Trim();
    }
}
