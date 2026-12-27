using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless scholarly metadata search against Crossref.
/// </summary>
public sealed class CrossrefSearchClient : IWebSearchProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public CrossrefSearchClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ScholarlySearch.SharedClient;
        _ownsClient = false;
    }

    public string Name => "Crossref";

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
            "https://api.crossref.org/works?query=" + Uri.EscapeDataString(cleaned) +
            "&rows=" + count +
            "&select=DOI,title,abstract,URL,container-title,issued,published,type";

        string body = await ScholarlySearch.GetAsync(_http, url, Name, cancellationToken);
        return ParseJson(body);
    }

    public static IReadOnlyList<WebSearchHit> ParseJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("message", out JsonElement message) ||
            !message.TryGetProperty("items", out JsonElement items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in items.EnumerateArray())
        {
            string title = ScholarlySearch.ReadFirstArrayString(item, "title");
            string url = ScholarlySearch.FirstNonEmpty(
                ScholarlySearch.DoiUrl(ScholarlySearch.ReadString(item, "DOI")),
                ScholarlySearch.ReadString(item, "URL"));
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string year = ReadYear(item);
            string venue = ScholarlySearch.ReadFirstArrayString(item, "container-title");
            string snippet = ScholarlySearch.JoinSnippet(
                year,
                venue,
                ScholarlySearch.StripMarkup(ScholarlySearch.ReadString(item, "abstract")));
            hits.Add(new WebSearchHit(title, url, snippet, "Crossref"));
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

    private static string ReadYear(JsonElement item)
    {
        foreach (string name in new[] { "issued", "published" })
        {
            if (!item.TryGetProperty(name, out JsonElement issued) ||
                !issued.TryGetProperty("date-parts", out JsonElement parts) ||
                parts.ValueKind != JsonValueKind.Array ||
                parts.GetArrayLength() == 0)
            {
                continue;
            }

            JsonElement first = parts[0];
            if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0 &&
                first[0].ValueKind == JsonValueKind.Number)
            {
                return first[0].GetRawText();
            }
        }

        return string.Empty;
    }
}
