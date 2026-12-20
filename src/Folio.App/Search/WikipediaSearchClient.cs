using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Folio.App.Search;

/// <summary>
/// Keyless last-resort fallback using the public Wikipedia search API.
/// Narrow coverage, but reliable when general web search is unavailable.
/// </summary>
public sealed class WikipediaSearchClient : IWebSearchProvider, IDisposable
{
    private static readonly Regex TagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly string _language;

    public WikipediaSearchClient(string language = "en", HttpClient? httpClient = null)
    {
        _language = string.IsNullOrWhiteSpace(language) ? "en" : language.Trim().ToLowerInvariant();
        if (httpClient is null)
        {
            _http = SharedHttpClient;
            _ownsClient = false;
        }
        else
        {
            _http = httpClient;
            _ownsClient = false;
        }
    }

    public string Name => "Wikipedia";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<WebSearchHit>();
        }

        string url =
            $"https://{_language}.wikipedia.org/w/api.php?action=query&list=search&format=json&utf8=1" +
            "&srlimit=" + Math.Clamp(maxResults, 1, 20) +
            "&srsearch=" + Uri.EscapeDataString(query.Trim());

        using HttpResponseMessage response = await SearchHttpRetry.SendAsync(
            _http,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", "Folio/1.0 (local research tool)");
                return request;
            },
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Wikipedia search failed ({(int)response.StatusCode}).");
        }

        return ParseJson(body, _language);
    }

    public static IReadOnlyList<WebSearchHit> ParseJson(string json, string language = "en")
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out JsonElement q) ||
            !q.TryGetProperty("search", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in results.EnumerateArray())
        {
            string title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            string snippetHtml = item.TryGetProperty("snippet", out var s) ? s.GetString() ?? "" : "";
            string snippet = WebUtility.HtmlDecode(TagRegex.Replace(snippetHtml, string.Empty)).Trim();
            string link = $"https://{language}.wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_'));
            hits.Add(new WebSearchHit(title.Trim(), link, snippet, "Wikipedia"));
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
}
