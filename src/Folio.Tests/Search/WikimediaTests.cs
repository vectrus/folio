using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Folio.App.Search;

namespace Folio.Tests.Search;

public class WikimediaTests
{
    private const string EnglishChapter = """
        <div><style>.x{color:red}</style><div class="ws-noexport ws-header">← Chapter 1 <div id="ws-data"><span id="ws-author">Old Writer</span>
        <span id="ws-year">1890</span><span id="ws-translator">Ann Example</span></div></div>
        <span class="pagenum" data-page-quality="QUALITY">73</span><p><span style="display:none">Layout 1</span><span>Y</span>ESTERDAY a <i>thief</i> stole
        my lamp<sup class="reference">[1]</sup>, he said.</p><p>Next day I bought one<br />of clay&#160;instead.</p></div>
        """;

    private readonly List<string> _asked = [];

    // ---- Wikisource ----

    [Fact]
    public async Task Wikisource_ReadsTheFittingChapter_AndSendsNoPassage()
    {
        var library = new WikisourceLibrary(Http(url => url switch
        {
            _ when Asks(url, "prefix:Talks and Letters/") => Found("Talks and Letters/Book 1/Chapter 2"),
            _ when url.Contains("list=search") && url.Contains("en.wikisource") && Asks(url, "old writer talks") => Found("Unrelated", "Talks and Letters", "Talks and Letters/Index"),
            _ when url.Contains("list=search") => Found(),
            _ => Page("Talks and Letters/Book 1/Chapter 2", EnglishChapter.Replace("QUALITY", "3")),
        }));

        var search = new BookSearch([new BookWish("Old Writer", "Talks: a new edition", "secret passage")], ["writer \"lamp\" -thief OR"], "nl");
        BookHit hit = Assert.Single(await library.SearchAsync(search, 3, default));
        BookText text = (await library.ReadAsync(hit, default))!;

        Assert.Equal("Talks and Letters, Book 1, Chapter 2", hit.Title);
        Assert.Equal("https://en.wikisource.org/wiki/Talks_and_Letters/Book_1/Chapter_2", hit.Url);
        Assert.Equal(("Old Writer", "Ann Example", "1890, text proofread"), (text.Author, text.Translator, text.Edition));
        Assert.Equal("YESTERDAY a thief stole my lamp, he said.\n\nNext day I bought one\nof clay instead.", text.Body);
        Assert.Contains(_asked, u => u.Contains("nl.wikisource.org"));
        Assert.DoesNotContain(_asked, u => u.Contains("secret") || u.Contains("passage"));
        // Signs and capital words of the queries do not steer the search engine.
        Assert.Contains(_asked, u => u.EndsWith("srsearch=writer lamp thief or"));
        Assert.Single(_asked, u => u.Contains("action=parse"));
    }

    [Fact]
    public async Task Wikisource_TriesAShorterTitle_WhenTheSpellingDiffers()
    {
        var library = new WikisourceLibrary(Http(url => !url.Contains("list=search") ? Page("Jan Havel", EnglishChapter)
            : url.EndsWith("srsearch=schrijver jan havel of") ? Found("Jan Havel") : Found()));
        var search = new BookSearch([new BookWish("Schrijver", "Jan Havel of de Koffieveilingen", "")], [], "nl");
        Assert.Equal("Jan Havel", (await library.SearchAsync(search, 3, default))[0].Title);
    }

    [Fact]
    public async Task Wikisource_PrefersProofreadText_AndTakesTwoChaptersOfAWork()
    {
        var library = new WikisourceLibrary(Http(url => url.Contains("list=search")
            ? Found("Raw", "Work/1", "Work/2", "Work/3", "Good")
            : Page(Value(url, "page"), EnglishChapter.Replace("QUALITY", Value(url, "page") == "Raw" ? "1" : "4"))));

        IReadOnlyList<BookHit> hits = await library.SearchAsync(new([], ["lamp thief"], "en"), 4, default);

        Assert.Equal(["Work, 1", "Good", "Work, 2", "Raw"], hits.Select(h => h.Title));
        Assert.EndsWith("text not proofread yet", (await library.ReadAsync(hits[3], default))!.Edition);
        Assert.EndsWith("text checked by two people", (await library.ReadAsync(hits[0], default))!.Edition);
    }

    [Theory]
    [InlineData("""<div class="ws-noexport ws-koptekst"><div class="ws-koptekst-auteur">Jan Schrijver</div><div class="ws-koptekst-vertaler">Vertaald door An Taal</div><table><tr><th class="ws-koptekst-info-druk">Vyfde druk</th><td class="ws-koptekst-info-druk">Rotterdam, 1881.</td></tr></table></div>""", "Vyfde druk, Rotterdam, 1881")]
    [InlineData("""<div class="ws-noexport"><table><tr><td><b>Boek</b> <i>door <a>Jan Schrijver</a></i>, <i>vertaald door <a>An Taal</a></i></td></tr></table></div>""", "")]
    public void Wikisource_ReadsBothDutchHeaders(string header, string edition)
    {
        BookText text = WikisourceLibrary.Parse("nl", "Boek/Één", $"<div>{header}<p>{new string('a', 60)}</p></div>", [])!.Text;
        Assert.Equal(("Jan Schrijver", "An Taal", edition), (text.Author, text.Translator, text.Edition));
        Assert.Equal("Boek, Één", text.Book.Title);
        Assert.Equal(new string('a', 60), text.Body);
    }

    [Fact]
    public void Wikisource_SkipsPagesThatOnlyPointToOthers()
    {
        string contents = "<p>A title page of a long work with a publisher.</p>" + string.Concat(Enumerable.Range(1, 3).Select(i => $"<a title=\"Work/{i}\">Chapter {i}</a><br>"));
        Assert.Null(WikisourceLibrary.Parse("en", "Work", contents, []));
        Assert.Null(WikisourceLibrary.Parse("en", "Work", $"<p>{new string('a', 90)}</p>", ["Translations_pages"]));
        Assert.Equal("author not named", WikisourceLibrary.Parse("en", "Work", $"<p>{new string('a', 90)}</p>", ["Poems"])!.Text.Book.Authors);
    }

    [Fact]
    public async Task Wikisource_OneLanguageThatFailsDoesNotStopTheOther()
    {
        var search = new BookSearch([], ["lamp thief"], "nl");
        var half = new WikisourceLibrary(Http(url => url.Contains("nl.") ? new HttpResponseMessage(HttpStatusCode.Forbidden)
            : url.Contains("list=search") ? Found("Good") : Page("Good", EnglishChapter)));
        Assert.Single(await half.SearchAsync(search, 3, default));

        var none = new WikisourceLibrary(Http(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => none.SearchAsync(search, 3, default));
        Assert.Equal("Wikisource refused the question (403).", error.Message);
    }

    // ---- Wikipedia ----

    [Fact]
    public async Task Wikipedia_TakesEnglishAndDutchInTurn()
    {
        var client = new WikipediaSearchClient(httpClient: Http(url => url.Contains("//nl.") ? Found("Olielamp") : Found("Oil lamp", "Lamp", "Light")));
        Assert.Equal(
            ["https://en.wikipedia.org/wiki/Oil_lamp", "https://nl.wikipedia.org/wiki/Olielamp", "https://en.wikipedia.org/wiki/Lamp"],
            (await client.SearchAsync("lamp", 3)).Select(h => h.Url));
        Assert.Equal(2, _asked.Count);

        await new WikipediaSearchClient("de", Http(_ => Found("Lampe"))).SearchAsync("lamp", 3);
        Assert.StartsWith("https://de.", _asked.Last());
        Assert.Equal(3, _asked.Count);
    }

    // ---- Wikiquote ----

    [Fact]
    public async Task Wikiquote_IsALead_WithTheSourceThatItGives()
    {
        const string english = """
            <div class="toc"><ul><li>Quotes about lamps and thieves</li></ul></div><h2>Quotes</h2><ul><li>Something else that is long enough.</li></ul>
            <h2>Misattributed</h2><ul><li>A <a>thief</a> stole my iron lamp.<ul><li>Talks, book 1, chapter 18.</li></ul></li></ul>
            """;
        const string dutch = """
            <ul><li><b>„Een dief stal mijn lamp.”</b></li></ul><dl><dd><ul><li>Origineel: <i>Lampas</i></li><li><u>Bron</u>: Gesprekken, 1.18</li></ul></dd></dl>
            """;
        var client = new WikiquoteSearchClient(Http(url => url.Contains("list=search") ? Found("Writer", "Second", "Third")
            : Value(url, "page") == "Second" ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Page("Writer", url.Contains("//nl.") ? dutch : english)));

        IReadOnlyList<WebSearchHit> hits = await client.SearchAsync("lamp thief dief", 5);

        Assert.Equal(5, hits.Count);
        Assert.Equal("A lead, not proof. “A thief stole my iron lamp.” Source that Wikiquote gives: Talks, book 1, chapter 18. Section on the page: Misattributed.", hits[0].Snippet);
        Assert.Equal("A lead, not proof. “Een dief stal mijn lamp.” Source that Wikiquote gives: Gesprekken, 1.18.", hits[1].Snippet);
        Assert.All(hits, h => Assert.StartsWith("A lead, not proof.", h.Snippet));
        Assert.Contains("names no source", WikiquoteSearchClient.BestQuote("<ul><li>A quote without any origin.</li></ul>", "quote"));
        Assert.Null(WikiquoteSearchClient.BestQuote("<p>No quotes.</p>", "quote"));
    }

    // ---- The shared route ----

    [Fact]
    public async Task ABusyWiki_IsAskedAgain_AndThenNamed()
    {
        HttpResponseMessage Busy(string wait)
        {
            HttpResponseMessage busy = Json(new { error = new { code = "maxlag" } });
            busy.Headers.Add("Retry-After", wait);
            return busy;
        }

        int calls = 0;
        var client = new WikipediaSearchClient("en", Http(_ => ++calls < 3 ? Busy("0") : Found("Lamp")));
        Assert.Single(await client.SearchAsync("lamp", 3));
        Assert.Equal(3, calls);
        Assert.All(_asked, u => Assert.Contains("maxlag=5", u));

        // A long wait would look like a hang.
        calls = -10;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new WikipediaSearchClient("en", Http(_ => { calls++; return Busy("600"); })).SearchAsync("lamp", 3));
        Assert.Equal("Wikipedia is busy now. Try again in a few minutes.", error.Message);
        Assert.Equal(-9, calls);
    }

    [Fact]
    public async Task AWikiOutOfReach_IsNamed()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new WikipediaSearchClient("en", Http(_ => throw new HttpRequestException("no route"))).SearchAsync("lamp", 3));
        Assert.StartsWith("Folio could not reach Wikipedia.", error.Message);
    }

    private HttpClient Http(Func<string, HttpResponseMessage> answer) => new(new Handler(request =>
    {
        Assert.Contains("github.com", request.Headers.UserAgent.ToString());
        string url = Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri);
        _asked.Add(url);
        return answer(url);
    }));

    private static bool Asks(string url, string words) => Value(url, "srsearch").Contains(words);

    private static string Value(string url, string name) => Regex.Match(url, $"[?&]{name}=([^&]*)").Groups[1].Value;

    private static HttpResponseMessage Found(params string[] titles) =>
        Json(new { query = new { search = titles.Select(title => new { ns = 0, title, snippet = "a <b>lamp</b>" }) } });

    private static HttpResponseMessage Page(string title, string text) =>
        Json(new { parse = new { title, text, categories = new[] { new { category = "Subpages" } } } });

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
