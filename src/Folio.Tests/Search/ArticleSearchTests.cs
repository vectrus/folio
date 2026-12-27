using Folio.App.Search;

namespace Folio.Tests.Search;

public class ArticleSearchTests
{
    [Fact]
    public void Doaj_ParsesFulltextLinkAndAbstract()
    {
        const string json = """
            {"results":[{"id":"abc123","bibjson":{"title":"Open journals","year":"2024","abstract":"A study of <b>open</b> access.","journal":{"title":"BMJ Open"},"link":[{"type":"fulltext","url":"https://bmjopen.bmj.com/example"}],"identifier":[{"type":"doi","id":"10.1136/example"}]}}]}
            """;

        var hits = DoajSearchClient.ParseJson(json);

        Assert.Single(hits);
        Assert.Equal("Open journals", hits[0].Title);
        Assert.Equal("https://bmjopen.bmj.com/example", hits[0].Url);
        Assert.Equal("DOAJ", hits[0].Provider);
        Assert.Contains("BMJ Open", hits[0].Snippet);
        Assert.Contains("A study of open access.", hits[0].Snippet);
    }

    [Fact]
    public void Doaj_FallsBackToDoiThenArticlePage()
    {
        const string json = """
            {"results":[
              {"id":"one","bibjson":{"title":"With DOI","identifier":[{"type":"doi","id":"10.1000/xyz"}]}},
              {"id":"two","bibjson":{"title":"No DOI"}}
            ]}
            """;

        var hits = DoajSearchClient.ParseJson(json);

        Assert.Equal("https://doi.org/10.1000/xyz", hits[0].Url);
        Assert.Equal("https://doaj.org/article/two", hits[1].Url);
    }

    [Fact]
    public void OpenAlex_ParsesWork()
    {
        const string json = """
            {"results":[{"id":"https://openalex.org/W1","doi":"https://doi.org/10.1371/journal.pone.0020961","display_name":"The Development of Open Access","publication_year":2011,"primary_location":{"landing_page_url":"https://doi.org/10.1371/journal.pone.0020961","source":{"display_name":"PLoS ONE"}}}]}
            """;

        var hits = OpenAlexSearchClient.ParseJson(json);

        Assert.Single(hits);
        Assert.Equal("https://doi.org/10.1371/journal.pone.0020961", hits[0].Url);
        Assert.Contains("2011", hits[0].Snippet);
        Assert.Contains("PLoS ONE", hits[0].Snippet);
        Assert.Equal("OpenAlex", hits[0].Provider);
    }

    [Fact]
    public void Crossref_ParsesTitleDoiAndYear()
    {
        const string json = """
            {"message":{"items":[{"DOI":"10.1136/bmjopen-2023-080629","title":["Group-format interventions"],"URL":"https://doi.org/10.1136/bmjopen-2023-080629","container-title":["BMJ Open"],"issued":{"date-parts":[[2024,6]]},"abstract":"<jats:p>Young people face stressors.</jats:p>"}]}}
            """;

        var hits = CrossrefSearchClient.ParseJson(json);

        Assert.Single(hits);
        Assert.Equal("Group-format interventions", hits[0].Title);
        Assert.Equal("https://doi.org/10.1136/bmjopen-2023-080629", hits[0].Url);
        Assert.Contains("2024", hits[0].Snippet);
        Assert.Contains("Young people face stressors.", hits[0].Snippet);
    }

    [Fact]
    public void PubMed_ParsesIdsAndSummary()
    {
        const string search = """
            {"esearchresult":{"idlist":["43235943"]}}
            """;
        const string summary = """
            {"result":{"uids":["43235943"],"43235943":{"uid":"43235943","pubdate":"2026 May 1","source":"J Assoc Physicians India","fulljournalname":"The Journal of the Association of Physicians of India","title":"Proposing a Universal Informed Written Consent.","authors":[{"name":"Chandra A"},{"name":"Pal J"}],"articleids":[{"idtype":"doi","value":"10.59556/japi.74.1318"}]}}}
            """;

        Assert.Equal(new[] { "43235943" }, PubMedSearchClient.ParseIds(search));
        var hits = PubMedSearchClient.ParseSummaryJson(summary);
        Assert.Single(hits);
        Assert.Equal("https://doi.org/10.59556/japi.74.1318", hits[0].Url);
        Assert.Contains("Chandra A", hits[0].Snippet);
        Assert.Equal("PubMed", hits[0].Provider);
    }

    [Fact]
    public void EuropePmc_ParsesCoreResult()
    {
        const string json = """
            {"resultList":{"result":[{"id":"40864719","source":"MED","pmid":"40864719","doi":"10.1126/sciadv.adt2792","title":"Estimating the predictability of questionable open-access journals.","journalTitle":"Sci Adv","pubYear":"2025","abstractText":"Open-access journals vary."}]}}
            """;

        var hits = EuropePmcSearchClient.ParseJson(json);

        Assert.Single(hits);
        Assert.Equal("https://doi.org/10.1126/sciadv.adt2792", hits[0].Url);
        Assert.Contains("Sci Adv", hits[0].Snippet);
        Assert.Contains("Open-access journals vary.", hits[0].Snippet);
        Assert.Equal("Europe PMC", hits[0].Provider);
    }

    [Fact]
    public void Arxiv_ParsesAtomEntry()
    {
        const string xml = """
            <?xml version='1.0' encoding='UTF-8'?>
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry>
                <id>http://arxiv.org/abs/2511.22965v1</id>
                <title>Research on Diamond Open Access</title>
                <link href="https://arxiv.org/abs/2511.22965v1" rel="alternate" type="text/html"/>
                <summary>This paper reviews Diamond Open Access journals.</summary>
                <published>2025-11-28T08:16:29Z</published>
                <author><name>Niels Taubert</name></author>
              </entry>
            </feed>
            """;

        var hits = ArxivSearchClient.ParseAtom(xml);

        Assert.Single(hits);
        Assert.Equal("https://arxiv.org/abs/2511.22965v1", hits[0].Url);
        Assert.Contains("2025", hits[0].Snippet);
        Assert.Contains("Niels Taubert", hits[0].Snippet);
        Assert.Equal("arXiv", hits[0].Provider);
    }

    [Fact]
    public void Interleave_MixesProvidersAndDedupesDois()
    {
        var doaj = new[]
        {
            new WebSearchHit("A", "https://doi.org/10.1/aaa", "s", "DOAJ"),
            new WebSearchHit("B", "https://doaj.org/article/b", "s", "DOAJ"),
        };
        var openAlex = new[]
        {
            new WebSearchHit("A again", "https://dx.doi.org/10.1/aaa", "s", "OpenAlex"),
            new WebSearchHit("C", "https://doi.org/10.1/ccc", "s", "OpenAlex"),
        };

        var hits = ArticleSearch.Interleave(new[] { doaj, openAlex }, 8);

        Assert.Equal(3, hits.Count);
        Assert.Equal("DOAJ", hits[0].Provider);
        Assert.Equal("DOAJ", hits[1].Provider);
        Assert.Equal("OpenAlex", hits[2].Provider);
        Assert.Equal("https://doi.org/10.1/ccc", hits[2].Url);
    }

    [Fact]
    public void MergeDedupe_TreatsDoiHostsAsSamePaper()
    {
        var hits = new[]
        {
            new WebSearchHit("A", "https://doi.org/10.1/xyz", "s1", "Crossref"),
            new WebSearchHit("A copy", "http://dx.doi.org/10.1/xyz/", "s2", "OpenAlex"),
        };

        var merged = WebSearchService.MergeDedupe(hits);
        Assert.Single(merged);
        Assert.Equal("Crossref", merged[0].Provider);
    }

    [Fact]
    public void SanitizeQuery_RemovesWildcards()
    {
        Assert.Equal("open access", ScholarlySearch.SanitizeQuery("open* access?"));
    }
}
