using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Folio.App.Search;

public sealed class TavilySearchClient : IWebSearchProvider, IDisposable
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(45) };

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly bool _ownsClient;

    public TavilySearchClient(string apiKey, HttpClient? httpClient = null)
    {
        _apiKey = (apiKey ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new ArgumentException("Tavily API key is required.", nameof(apiKey));
        }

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

    public string Name => "Tavily";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<WebSearchHit>();
        }

        int count = Math.Clamp(maxResults, 1, 10);
        var payload = new
        {
            api_key = _apiKey,
            query = query.Trim(),
            max_results = count,
            include_answer = false,
            search_depth = "basic",
        };
        string payloadJson = JsonSerializer.Serialize(payload);

        using HttpResponseMessage response = await SearchHttpRetry.SendAsync(
            _http,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
                request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
                return request;
            },
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Tavily search failed ({(int)response.StatusCode}): {TrimError(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in results.EnumerateArray())
        {
            string title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            string url = item.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            string snippet = item.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            hits.Add(new WebSearchHit(title.Trim(), url.Trim(), snippet.Trim(), Name));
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

    private static string TrimError(string body)
    {
        string trimmed = (body ?? string.Empty).Trim().Replace('\n', ' ');
        return trimmed.Length > 180 ? trimmed[..180] + "…" : trimmed;
    }
}
