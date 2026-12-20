using System.Net;
using System.Net.Http;
using AngleSharp.Html.Parser;

namespace Folio.App.Search;

/// <summary>
/// Keyless fallback: scrapes the DuckDuckGo HTML endpoint. Used when Tavily/Brave
/// are missing, rate limited, or failing. No API key required.
/// </summary>
public sealed class DuckDuckGoSearchClient : IWebSearchProvider, IDisposable
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public DuckDuckGoSearchClient(HttpClient? httpClient = null)
    {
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

    public string Name => "DuckDuckGo";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<WebSearchHit>();
        }

        using HttpResponseMessage response = await SearchHttpRetry.SendAsync(
            _http,
            () =>
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query.Trim()));
                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
                request.Headers.TryAddWithoutValidation("Accept", "text/html");
                request.Headers.TryAddWithoutValidation("Accept-Language", "en,nl;q=0.8");
                return request;
            },
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"DuckDuckGo search failed ({(int)response.StatusCode}).");
        }

        IReadOnlyList<WebSearchHit> hits = ParseHtml(body, Math.Clamp(maxResults, 1, 20));
        if (hits.Count == 0 && body.Contains("anomaly", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("DuckDuckGo blocked the request (bot check).");
        }

        return hits;
    }

    public static IReadOnlyList<WebSearchHit> ParseHtml(string html, int maxResults)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return Array.Empty<WebSearchHit>();
        }

        var document = new HtmlParser().ParseDocument(html);
        var hits = new List<WebSearchHit>();
        foreach (var result in document.QuerySelectorAll("div.result"))
        {
            if (result.ClassList.Contains("result--ad"))
            {
                continue;
            }

            var link = result.QuerySelector("a.result__a");
            if (link is null)
            {
                continue;
            }

            string title = WebUtility.HtmlDecode(link.TextContent ?? string.Empty).Trim();
            string url = UnwrapRedirect(link.GetAttribute("href"));
            string snippet = WebUtility.HtmlDecode(
                result.QuerySelector(".result__snippet")?.TextContent ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            hits.Add(new WebSearchHit(title, url, snippet, "DuckDuckGo"));
            if (hits.Count >= maxResults)
            {
                break;
            }
        }

        return hits;
    }

    internal static string UnwrapRedirect(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return string.Empty;
        }

        string value = href.Trim();
        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "https:" + value;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
            uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/l/", StringComparison.Ordinal))
        {
            foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith("uddg=", StringComparison.Ordinal))
                {
                    return Uri.UnescapeDataString(part["uddg=".Length..]);
                }
            }
        }

        return value;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
