using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless biomedical article search against NCBI PubMed.
/// </summary>
public sealed class PubMedSearchClient : IWebSearchProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public PubMedSearchClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ScholarlySearch.SharedClient;
        _ownsClient = false;
    }

    public string Name => "PubMed";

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
        string term = cleaned.Contains(' ') ? "\"" + cleaned + "\"" : cleaned;
        string searchUrl =
            "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esearch.fcgi?db=pubmed&retmode=json&tool=Folio" +
            "&retmax=" + count +
            "&term=" + Uri.EscapeDataString(term);

        string searchBody = await ScholarlySearch.GetAsync(_http, searchUrl, Name, cancellationToken);
        IReadOnlyList<string> ids = ParseIds(searchBody);
        if (ids.Count == 0)
        {
            return Array.Empty<WebSearchHit>();
        }

        string summaryUrl =
            "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esummary.fcgi?db=pubmed&retmode=json&tool=Folio" +
            "&id=" + Uri.EscapeDataString(string.Join(",", ids));
        string summaryBody = await ScholarlySearch.GetAsync(_http, summaryUrl, Name, cancellationToken);
        return ParseSummaryJson(summaryBody);
    }

    public static IReadOnlyList<string> ParseIds(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("esearchresult", out JsonElement result) ||
            !result.TryGetProperty("idlist", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (JsonElement id in ids.EnumerateArray())
        {
            string? value = id.GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                list.Add(value.Trim());
            }
        }

        return list;
    }

    public static IReadOnlyList<WebSearchHit> ParseSummaryJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out JsonElement result) ||
            result.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<WebSearchHit>();
        }

        IReadOnlyList<string> uids;
        if (result.TryGetProperty("uids", out JsonElement uidArray) && uidArray.ValueKind == JsonValueKind.Array)
        {
            uids = uidArray.EnumerateArray()
                .Select(u => u.GetString() ?? string.Empty)
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .ToList();
        }
        else
        {
            uids = result.EnumerateObject()
                .Select(p => p.Name)
                .Where(n => n != "uids")
                .ToList();
        }

        var hits = new List<WebSearchHit>();
        foreach (string uid in uids)
        {
            if (!result.TryGetProperty(uid, out JsonElement item) || item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string title = ScholarlySearch.ReadString(item, "title") ?? string.Empty;
            string doi = ReadDoi(item);
            string url = ScholarlySearch.FirstNonEmpty(
                ScholarlySearch.DoiUrl(doi),
                "https://pubmed.ncbi.nlm.nih.gov/" + uid + "/");
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string snippet = ScholarlySearch.JoinSnippet(
                ScholarlySearch.ReadString(item, "pubdate"),
                ScholarlySearch.FirstNonEmpty(
                    ScholarlySearch.ReadString(item, "fulljournalname"),
                    ScholarlySearch.ReadString(item, "source")),
                ReadAuthors(item));
            hits.Add(new WebSearchHit(title.Trim(), url, snippet, "PubMed"));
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

    private static string ReadDoi(JsonElement item)
    {
        if (!item.TryGetProperty("articleids", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        foreach (JsonElement id in ids.EnumerateArray())
        {
            string type = ScholarlySearch.ReadString(id, "idtype") ?? string.Empty;
            if (type.Equals("doi", StringComparison.OrdinalIgnoreCase))
            {
                return ScholarlySearch.ReadString(id, "value") ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static string ReadAuthors(JsonElement item)
    {
        if (!item.TryGetProperty("authors", out JsonElement authors) || authors.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var names = new List<string>();
        foreach (JsonElement author in authors.EnumerateArray())
        {
            string? name = ScholarlySearch.ReadString(author, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name.Trim());
            }

            if (names.Count >= 3)
            {
                break;
            }
        }

        return names.Count == 0 ? string.Empty : string.Join(", ", names);
    }
}
