using System.Net.Http;
using System.Xml.Linq;

namespace Folio.App.Search;

/// <summary>
/// Keyless preprint search against the arXiv Atom API.
/// </summary>
public sealed class ArxivSearchClient : IWebSearchProvider, IDisposable
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public ArxivSearchClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ScholarlySearch.SharedClient;
        _ownsClient = false;
    }

    public string Name => "arXiv";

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
            "https://export.arxiv.org/api/query?search_query=" +
            Uri.EscapeDataString("all:\"" + cleaned.Replace("\"", string.Empty) + "\"") +
            "&start=0&max_results=" + count;

        string body = await ScholarlySearch.GetAsync(_http, url, Name, cancellationToken);
        return ParseAtom(body);
    }

    public static IReadOnlyList<WebSearchHit> ParseAtom(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return Array.Empty<WebSearchHit>();
        }

        XDocument doc = XDocument.Parse(xml);
        var hits = new List<WebSearchHit>();
        foreach (XElement entry in doc.Descendants(Atom + "entry"))
        {
            string title = ScholarlySearch.StripMarkup(entry.Element(Atom + "title")?.Value);
            string url = PickUrl(entry);
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            string published = entry.Element(Atom + "published")?.Value ?? string.Empty;
            if (published.Length >= 4)
            {
                published = published[..4];
            }

            string authors = string.Join(
                ", ",
                entry.Elements(Atom + "author")
                    .Select(a => a.Element(Atom + "name")?.Value?.Trim())
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Take(3)!);
            string snippet = ScholarlySearch.JoinSnippet(
                published,
                authors,
                ScholarlySearch.StripMarkup(entry.Element(Atom + "summary")?.Value));
            hits.Add(new WebSearchHit(title, url, snippet, "arXiv"));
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

    private static string PickUrl(XElement entry)
    {
        foreach (XElement link in entry.Elements(Atom + "link"))
        {
            string? rel = link.Attribute("rel")?.Value;
            string? href = link.Attribute("href")?.Value;
            if (string.Equals(rel, "alternate", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(href))
            {
                return href.Trim();
            }
        }

        string id = entry.Element(Atom + "id")?.Value?.Trim() ?? string.Empty;
        return id.Replace("http://arxiv.org/", "https://arxiv.org/", StringComparison.OrdinalIgnoreCase);
    }
}
