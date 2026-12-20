using Folio.App.Search;

namespace Folio.Tests.Search;

public class WebSearchFallbackTests
{
    private sealed class FakeProvider(string name, Func<string, IReadOnlyList<WebSearchHit>> search) : IWebSearchProvider
    {
        public int Calls { get; private set; }

        public string Name => name;

        public Task<IReadOnlyList<WebSearchHit>> SearchAsync(
            string query, int maxResults, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(search(query));
        }
    }

    private static WebSearchHit Hit(string provider, string url = "https://x.test/1") =>
        new("T", url, "s", provider);

    private static FakeProvider Failing(string name) =>
        new(name, _ => throw new InvalidOperationException("boom"));

    [Fact]
    public async Task PrimaryWorks_FallbacksNotCalled()
    {
        var primary = new FakeProvider("Tavily", _ => new[] { Hit("Tavily") });
        var fallback = new FakeProvider("DuckDuckGo", _ => new[] { Hit("DuckDuckGo", "https://d.test") });

        var result = await WebSearchService.SearchWithProvidersAsync(
            new[] { primary }, new[] { fallback }, new[] { "q" }, 5);

        Assert.Single(result.Hits);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task PrimaryFails_FallsBackToNext()
    {
        var primary = Failing("Tavily");
        var brave = Failing("Brave");
        var ddg = new FakeProvider("DuckDuckGo", _ => new[] { Hit("DuckDuckGo", "https://d.test") });
        var wiki = new FakeProvider("Wikipedia", _ => new[] { Hit("Wikipedia", "https://w.test") });

        var result = await WebSearchService.SearchWithProvidersAsync(
            new[] { primary }, new IWebSearchProvider[] { brave, ddg, wiki }, new[] { "q" }, 5);

        Assert.Single(result.Hits);
        Assert.Equal("DuckDuckGo", result.Hits[0].Provider);
        Assert.Equal(0, wiki.Calls);
        Assert.Contains(result.Warnings, w => w.Contains("Tavily", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, w => w.Contains("Fell back to DuckDuckGo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrimaryEmpty_FallsBack()
    {
        var primary = new FakeProvider("Brave", _ => Array.Empty<WebSearchHit>());
        var ddg = new FakeProvider("DuckDuckGo", _ => new[] { Hit("DuckDuckGo") });

        var result = await WebSearchService.SearchWithProvidersAsync(
            new[] { primary }, new[] { ddg }, new[] { "q" }, 5);

        Assert.Single(result.Hits);
        Assert.Equal(1, ddg.Calls);
    }

    [Fact]
    public async Task NoPrimaryProviders_UsesFallbacks()
    {
        var ddg = new FakeProvider("DuckDuckGo", _ => new[] { Hit("DuckDuckGo") });

        var result = await WebSearchService.SearchWithProvidersAsync(
            Array.Empty<IWebSearchProvider>(), new[] { ddg }, new[] { "q" }, 5);

        Assert.Single(result.Hits);
    }

    [Fact]
    public async Task AllFail_ReturnsNoResultsWithWarnings()
    {
        var result = await WebSearchService.SearchWithProvidersAsync(
            new[] { Failing("Tavily") },
            new[] { Failing("DuckDuckGo"), Failing("Wikipedia") },
            new[] { "q" },
            5);

        Assert.Empty(result.Hits);
        Assert.Equal(3, result.Warnings.Count);
        Assert.Contains("no results", result.StatusSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FallbackIsPerQuery()
    {
        var primary = new FakeProvider("Tavily", q => q == "good"
            ? new[] { Hit("Tavily", "https://t.test") }
            : Array.Empty<WebSearchHit>());
        var ddg = new FakeProvider("DuckDuckGo", _ => new[] { Hit("DuckDuckGo", "https://d.test") });

        var result = await WebSearchService.SearchWithProvidersAsync(
            new[] { primary }, new[] { ddg }, new[] { "good", "bad" }, 5);

        Assert.Equal(2, result.Hits.Count);
        Assert.Equal(1, ddg.Calls);
    }

    [Fact]
    public void DuckDuckGo_ParsesResultsAndUnwrapsRedirects()
    {
        const string html = """
            <html><body>
            <div class="result results_links web-result">
              <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fpage%3Fa%3D1&amp;rut=abc">Example &amp; Page</a>
              <a class="result__snippet">A useful snippet.</a>
            </div>
            <div class="result result--ad"><a class="result__a" href="https://ad.test">Ad</a></div>
            <div class="result"><a class="result__a" href="https://direct.test/x">Direct</a></div>
            </body></html>
            """;

        var hits = DuckDuckGoSearchClient.ParseHtml(html, 10);

        Assert.Equal(2, hits.Count);
        Assert.Equal("Example & Page", hits[0].Title);
        Assert.Equal("https://example.com/page?a=1", hits[0].Url);
        Assert.Equal("A useful snippet.", hits[0].Snippet);
        Assert.Equal("https://direct.test/x", hits[1].Url);
    }

    [Fact]
    public void Wikipedia_ParsesJson()
    {
        const string json = """
            {"query":{"search":[{"title":"Eiffel Tower","snippet":"The <span class=\"searchmatch\">Eiffel</span> Tower is &quot;iron&quot;"}]}}
            """;

        var hits = WikipediaSearchClient.ParseJson(json);

        Assert.Single(hits);
        Assert.Equal("https://en.wikipedia.org/wiki/Eiffel_Tower", hits[0].Url);
        Assert.Equal("The Eiffel Tower is \"iron\"", hits[0].Snippet);
    }
}
