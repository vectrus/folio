using Folio.App.Search;

namespace Folio.Tests.Search;

public class WebSearchServiceTests
{
    [Fact]
    public void ParseQueries_TakesDistinctLines()
    {
        var queries = WebSearchService.ParseQueries("one\none\ntwo\n\nthree\nfour", maxQueries: 3);
        Assert.Equal(new[] { "one", "two", "three" }, queries);
    }

    [Fact]
    public void MergeDedupe_ByUrl()
    {
        var hits = new[]
        {
            new WebSearchHit("A", "https://example.com/a", "s1", "Tavily"),
            new WebSearchHit("A again", "https://example.com/a", "s2", "Brave"),
            new WebSearchHit("B", "https://example.com/b", "s3", "Brave"),
        };

        var merged = WebSearchService.MergeDedupe(hits);
        Assert.Equal(2, merged.Count);
        Assert.Equal("https://example.com/a", merged[0].Url);
        Assert.Equal("https://example.com/b", merged[1].Url);
    }

    [Fact]
    public void FormatMarkdown_IncludesQueriesAndHits()
    {
        string md = WebSearchService.FormatMarkdown(
            new[] { "climate" },
            new[] { new WebSearchHit("Title", "https://x.test", "Snippet here", "Tavily") });

        Assert.Contains("climate", md);
        Assert.Contains("https://x.test", md);
        Assert.Contains("Snippet here", md);
        Assert.Contains("Tavily", md);
    }
}
