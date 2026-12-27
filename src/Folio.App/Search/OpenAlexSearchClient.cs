using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless scholarly work search against OpenAlex.
/// </summary>
public sealed class OpenAlexSearchClient : IWebSearchProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public OpenAlexSearchClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ScholarlySearch.SharedClient;
        _ownsClient = false;
    }

    public string Name => "OpenAlex";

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
            "https://api.openalex.org/works?search=" + Uri.EscapeDataString(cleaned) +
            "&per_page=" + count +
            "&select=id,doi,title,display_name,publication_year,primary_location";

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
            string title = ScholarlySearch.FirstNonEmpty(
                ScholarlySearch.ReadString(item, "display_name"),
                ScholarlySearch.ReadString(item, "title"));
            string url = PickUrl(item);
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string year = ScholarlySearch.ReadString(item, "publication_year") ?? string.Empty;
            string venue = string.Empty;
            if (item.TryGetProperty("primary_location", out JsonElement location) &&
                location.ValueKind == JsonValueKind.Object &&
                location.TryGetProperty("source", out JsonElement source) &&
                source.ValueKind == JsonValueKind.Object)
            {
                venue = ScholarlySearch.ReadString(source, "display_name") ?? string.Empty;
            }

            string snippet = ScholarlySearch.JoinSnippet(
                year,
                venue,
                ScholarlySearch.ReconstructOpenAlexAbstract(item));
            hits.Add(new WebSearchHit(title, url, snippet, "OpenAlex"));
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

        if (item.TryGetProperty("primary_location", out JsonElement location) &&
            location.ValueKind == JsonValueKind.Object)
        {
            string landing = ScholarlySearch.FirstNonEmpty(
                ScholarlySearch.ReadString(location, "landing_page_url"),
                ScholarlySearch.ReadString(location, "pdf_url"));
            if (!string.IsNullOrWhiteSpace(landing))
            {
                return landing;
            }
        }

        return ScholarlySearch.ReadString(item, "id") ?? string.Empty;
    }
}
