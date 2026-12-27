using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Search;

/// <summary>
/// Keyless last-resort fallback using the public Wikipedia search API.
/// Narrow coverage, but reliable when general web search is unavailable.
/// </summary>
/// <param name="language">One language, such as "en". Without it, English and Dutch take turns.</param>
public sealed class WikipediaSearchClient(string? language = null, HttpClient? httpClient = null) : IWebSearchProvider
{
    private readonly IReadOnlyList<string> _languages =
        string.IsNullOrWhiteSpace(language) ? ["en", "nl"] : [language.Trim().ToLowerInvariant()];

    public string Name => "Wikipedia";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        int count = Math.Clamp(maxResults, 1, 20);
        return await WikimediaApi.InTurnAsync(
            _languages, count, cancellationToken,
            language => WikimediaApi.SearchAsync(httpClient, Name, language, query.Trim(), count, cancellationToken));
    }

    public static IReadOnlyList<WebSearchHit> ParseJson(string json, string language = "en")
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return WikimediaApi.Hits(doc.RootElement, "Wikipedia", language);
    }
}
