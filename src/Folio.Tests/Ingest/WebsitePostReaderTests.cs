using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

/// <summary>An invented website about lamps. No test uses the network.</summary>
public class WebsitePostReaderTests
{
    internal sealed class Site(Dictionary<string, string> pages) : IWebPageFetcher
    {
        public Task<WebPageFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(pages.TryGetValue(uri.PathAndQuery, out string? body)
                ? WebPageFetchResult.Ok("text/html", body)
                : WebPageFetchResult.Fail("The page does not answer."));
    }

    private const string More = "Whoever trims the wick keeps the flame low, saves oil, and still reads until the ferry leaves at ten in the evening.";

    internal static string Page(string title, string language, string body, string? date = "2026-03-04T08:00:00+00:00", string? main = null) =>
        $"""
         <html lang="{language}"><head><title>{title} - Lamps</title>
         {(date is null ? "" : $"<meta property=\"article:published_time\" content=\"{date}\">")}
         {(main is null ? "" : $"<link rel=\"alternate\" hreflang=\"nl\" href=\"{main}\"><link rel=\"alternate\" hreflang=\"en\" href=\"{main}?lang=en\"><link rel=\"alternate\" hreflang=\"x-default\" href=\"{main}\">")}
         </head><body><header><nav><a href="/">Home</a></nav></header>
         <main><header><h1>{title}</h1></header><article>{body}<div class="share">Share this</div></article></main></body></html>
         """;

    internal static Dictionary<string, string> Lamps() => new()
    {
        ["/robots.txt"] = "User-agent: *\nSitemap: https://lamps.example/index-of-maps.xml",
        ["/index-of-maps.xml"] = "<sitemapindex><sitemap><loc>https://lamps.example/posts.xml</loc></sitemap></sitemapindex>",
        ["/posts.xml"] = "<urlset><url><loc>https://lamps.example/</loc></url><url><loc>https://lamps.example/lamp/</loc></url>" +
                         "<url><loc>https://lamps.example/lamp/?lang=en</loc></url><url><loc>https://lamps.example/gone/</loc></url>" +
                         "<url><loc>https://other.example/not-mine/</loc></url></urlset>",
        ["/feed/"] = "<rss><channel><link>https://lamps.example/</link><item><link>https://lamps.example/newest/</link></item></channel></rss>",
        ["/"] = Page("Home", "nl", "<p>Welcome.</p>", date: null),
        ["/lamp/"] = Page("De lamp", "nl", $"<p>Een lamp is <em>geen</em> zon. {More}</p>", main: "https://lamps.example/lamp/"),
        ["/lamp/?lang=en"] = Page("The lamp", "en", $"<p>A lamp is no sun. {More}</p>", main: "https://lamps.example/lamp/"),
        ["/newest/"] = Page("Newest", "nl", $"<p>Fresh light. {More}</p>", "2026-05-06T08:00:00+00:00"),
    };

    [Fact]
    public async Task ReadsSitemapAndFeed_KeepsPostsOnly_AndNamesWhatItCouldNotRead()
    {
        WebsitePosts found = await WebsitePostReader.ReadAsync("lamps.example", new Site(Lamps()));

        Assert.Equal(["Newest", "De lamp", "The lamp"], found.Posts.Select(p => p.Title));
        Assert.Equal(["nl", "nl", "en"], found.Posts.Select(p => p.Language));
        Assert.Equal([null, null, "https://lamps.example/lamp/"], found.Posts.Select(p => p.TranslationOf));
        Assert.Equal(new DateTimeOffset(2026, 5, 6, 8, 0, 0, TimeSpan.Zero), found.Posts[0].Date);
        Assert.Equal(("https://lamps.example/gone/", "The page does not answer."), Assert.Single(found.Unread));
        Assert.Equal("# De lamp\n\nEen lamp is *geen* zon. " + More, found.Posts[1].Markdown.Trim());
    }

    [Fact]
    public async Task ASiteWithoutAListOfPages_GetsAWayOut()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => WebsitePostReader.ReadAsync("lamps.example", new Site([])));
        Assert.Contains("Import from URL", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => WebsitePostReader.ReadAsync("ftp://lamps.example", new Site([])));
    }

    [Fact]
    public void TheTextKeepsItsShape_AndLosesThePageParts()
    {
        const string body = """
            <h2>Two <strong>kinds</strong></h2><p>See <a href="/lamp/">the lamp</a>.<br>Next line.</p>
            <ul><li>Oil</li><li>Gas<ol><li>Town gas</li></ol></li></ul>
            <blockquote><p>Light is slow.</p></blockquote><aside><p>In the margin.</p></aside>
            <pre><code>on = 1
            off = 0</code></pre>
            <table><tr><th>Lamp</th><th>Watt</th></tr><tr><td>A</td><td>7</td></tr></table>
            <script>alert(1)</script><form>Subscribe</form><p class="author">About me</p>
            """;
        WebsitePost post = WebsitePostReader.ReadPost(Page("Kinds", "en", body), new Uri("https://lamps.example/kinds/"), out string? problem)!;

        Assert.Null(problem);
        string text = post.Markdown.Replace("\r\n", "\n");
        foreach (string part in new[]
                 {
                     "# Kinds\n", "## Two **kinds**", "[the lamp](https://lamps.example/lamp/)", "- Oil\n", "Town gas",
                     "> Light is slow.", "> In the margin.", "```\non = 1", "| Lamp | Watt |", "| A | 7 |",
                 })
        {
            Assert.Contains(part, text);
        }

        foreach (string part in new[] { "alert", "Subscribe", "About me", "Share this", "Home" })
        {
            Assert.DoesNotContain(part, text);
        }
    }
}
