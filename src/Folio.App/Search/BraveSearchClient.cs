using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

public sealed class BraveSearchClient : IWebSearchProvider, IDisposable
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(45) };

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly bool _ownsClient;

    public BraveSearchClient(string apiKey, HttpClient? httpClient = null)
    {
        _apiKey = (apiKey ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new ArgumentException("Brave API key is required.", nameof(apiKey));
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

    public string Name => "Brave";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<WebSearchHit>();
        }

        int count = Math.Clamp(maxResults, 1, 20);
        string url =
            "https://api.search.brave.com/res/v1/web/search?q=" +
            Uri.EscapeDataString(query.Trim()) +
            "&count=" + count;

        using HttpResponseMessage response = await SearchHttpRetry.SendAsync(
            _http,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Headers.TryAddWithoutValidation("X-Subscription-Token", _apiKey);
                return request;
            },
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Brave search failed ({(int)response.StatusCode}): {TrimError(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("web", out JsonElement web) ||
            !web.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WebSearchHit>();
        }

        var hits = new List<WebSearchHit>();
        foreach (JsonElement item in results.EnumerateArray())
        {
            string title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            string link = item.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            string snippet = item.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(link) && string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            hits.Add(new WebSearchHit(title.Trim(), link.Trim(), snippet.Trim(), Name));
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
