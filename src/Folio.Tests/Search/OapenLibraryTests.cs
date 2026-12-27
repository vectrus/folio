using System.Net.Http;
using System.Text;
using Folio.App.Search;

namespace Folio.Tests.Search;

/// <summary>Every book, name, and file here is invented. Nothing goes over the network.</summary>
public sealed class OapenLibraryTests : IDisposable
{
    private const string Direct = "https://library.oapen.org/bitstream/handle/20.500.12657/";
    private const string Files = "https://library.oapen.org/bitstream/20.500.12657/";

    private const string TidesPdf = Direct + "12/tides.pdf?sequence=1";
    private const string TidesText = Direct + "12/tides.pdf.txt?sequence=2";

    private static readonly string Catalog = string.Join("\r\n",
        "publication_title\ttitle_url\tfirst_author\ttitle_id\tnotes\tpublisher_name\tdate_monograph_published_print\tfirst_editor",
        Row("Lamps of the North : A History of Light", Files + "11/1/lamps.pdf||" + Files + "11/2/lamps.epub", "Doe, Ann", "11", "by-nc-nd/4.0/legalcode", "Lantern Press", ""),
        Row("Harbours and Tides", Files + "12/1/tides.pdf", "", "12", "by-4.0/", "Quay Press", "Roe, Bob"),
        Row("Lamps without a file", "", "Doe, Ann", "13", "by/4.0/", "Lantern Press", ""),
        Row("Lamps as an ebook only", Files + "14/1/lamps.epub", "Doe, Ann", "14", "by/4.0/", "Lantern Press", ""));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "Folio-oapen-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _requests = [];
    private readonly Dictionary<string, Func<byte[]>> _site = [];

    public OapenLibraryTests() => _site[OapenLibrary.CatalogAddress] = () => Encoding.UTF8.GetBytes(Catalog);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task ABook_IsFoundOnThisComputer_AndItsReadyTextIsRead()
    {
        _site[Oai("11")] = () => Record("author", ["Doe, Ann", "Poe, Cy"], Files + "11/1/lamps.pdf", 900, Files + "11/3/lamps.pdf.txt");
        _site[Direct + "11/lamps.pdf.txt?sequence=3"] = () => Encoding.UTF8.GetBytes("Contents\nThe keeper wrote: a tall ship passed the light-\nhouse at dawn – café.\n" + Lines(80));
        OapenLibrary library = Library();
        BookHit book = Assert.Single(await library.SearchAsync(new([new BookWish("Ann Doe", "Lamps of the North", "secret passage")], [], "nl"), 3, default));
        Assert.Equal(("20.500.12657/11", "Lamps of the North: A History of Light", "https://library.oapen.org/handle/20.500.12657/11"), (book.Id, book.Title, book.Url));

        BookText text = (await library.ReadAsync(book, default))!;
        Assert.Equal("Ann Doe, Cy Poe", text.Author);
        Assert.Equal("Lantern Press, 2020, licence CC BY-NC-ND 4.0", text.Edition);
        Assert.Contains("a tall ship passed the lighthouse at dawn – café.", text.Body);
        Assert.Contains("\n\n", text.Body);

        // The second time, everything comes from this computer. No search word ever went out.
        Assert.Equal(text, await Library().ReadAsync(book, default));
        Assert.Equal([OapenLibrary.CatalogAddress, Oai("11"), Direct + "11/lamps.pdf.txt?sequence=3"], _requests);
    }

    [Fact]
    public async Task WithoutAReadyText_ThePdfIsRead_AndOnlyItsTextIsKept()
    {
        const string Sentence = "The harbour master counted every tide of that long winter and wrote them all down in a small green book.";
        _site[Oai("12")] = () => Record("editor", ["Roe, Bob"], Files + "12/1/tides.pdf", 900, null);
        _site[TidesPdf] = () => FixtureFactory.BuildMinimalPdf(Sentence);
        BookText text = (await Library().ReadAsync(await Tides(), default))!;
        Assert.Equal(("Bob Roe (ed.)", "Quay Press, 2020, licence CC BY 4.0"), (text.Author, text.Edition));
        Assert.Contains("harbour master counted every tide", text.Body);
        Assert.Empty(Directory.GetFiles(_root, "*.pdf", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ThePdfOfTheCatalogue_IsUsedWhenTheRecordFails()
    {
        _site[Oai("12")] = () => throw new HttpRequestException("503");
        _site[TidesPdf] = () => FixtureFactory.BuildMinimalPdf(null);
        // Only pictures of pages: no text, so no book.
        Assert.Null(await Library().ReadAsync(await Tides(), default));
        Assert.Equal(TidesPdf, _requests[^1]);
    }

    [Fact]
    public async Task AFileThatIsTooLarge_IsNotDownloaded()
    {
        _site[Oai("12")] = () => Record("editor", ["Roe, Bob"], Files + "12/1/tides.pdf", 41_000_000, null);
        Assert.Null(await Library().ReadAsync(await Tides(), default));
        Assert.Equal(Oai("12"), _requests[^1]);
    }

    [Fact]
    public async Task ARobotCheck_IsNeverReadAsABook_AndTheMessageSaysWhereToGo()
    {
        _site[Oai("12")] = () => Record("editor", ["Roe, Bob"], Files + "12/1/tides.pdf", 900, Files + "12/2/tides.pdf.txt");
        _site[TidesText] = () => Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?>\n<!DOCTYPE html><title>Are you a robot?</title>" + Lines(20));
        BookHit book = await Tides();
        var problem = await Assert.ThrowsAsync<IOException>(() => Library().ReadAsync(book, default));
        Assert.Contains("https://library.oapen.org/handle/20.500.12657/12", problem.Message);
        Assert.Equal(TidesText, Assert.Single(_requests, r => r.Contains("bitstream")));
        Assert.Empty(Directory.GetFiles(_root, "*_12.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ABusyServer_IsAskedOnceMore()
    {
        int tries = 0;
        _site[Oai("12")] = () => Record("editor", ["Roe, Bob"], Files + "12/1/tides.pdf", 900, Files + "12/2/tides.pdf.txt");
        _site[TidesText] = () => ++tries == 1
            ? throw new HttpRequestException("busy", null, System.Net.HttpStatusCode.InternalServerError)
            : Encoding.UTF8.GetBytes(Lines(20));
        Assert.StartsWith("Line 1 tells", (await Library().ReadAsync(await Tides(), default))!.Body);
        Assert.Equal(2, tries);
    }

    [Fact]
    public async Task ASilentServer_IsLeftAloneAfterTwoTries_AndAStopStaysAStop()
    {
        _site[Oai("12")] = () => throw new TaskCanceledException("time limit");
        BookHit book = await Tides();
        await Assert.ThrowsAsync<IOException>(() => Library().ReadAsync(book, default));
        Assert.Equal([OapenLibrary.CatalogAddress, Oai("12"), Oai("12")], _requests);

        using var stop = new CancellationTokenSource();
        _site[Oai("12")] = () =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Library().ReadAsync(book, stop.Token));
        Assert.Equal(4, _requests.Count);
    }

    [Fact]
    public async Task ACatalogueProblem_IsSaidPlainly_AndAnOldCatalogueIsBetterThanNone()
    {
        Func<byte[]> good = _site[OapenLibrary.CatalogAddress];
        _site[OapenLibrary.CatalogAddress] = () => Encoding.UTF8.GetBytes("<html>Moved</html>");
        var search = new BookSearch([new BookWish("", "Harbours and Tides", "")], [], "en");
        var problem = await Assert.ThrowsAsync<IOException>(() => Library().SearchAsync(search, 3, default));
        Assert.Contains("could not get the catalogue of OAPEN", problem.Message);

        _site[OapenLibrary.CatalogAddress] = good;
        Assert.Single(await Library().SearchAsync(search, 3, default));
        File.SetLastWriteTimeUtc(Path.Combine(_root, "books.tsv"), DateTime.UtcNow.AddDays(-60));
        _site[OapenLibrary.CatalogAddress] = () => throw new HttpRequestException("offline");
        Assert.Single(await Library().SearchAsync(search, 3, default));
    }

    [Fact]
    public void ABrokenWord_IsMadeWhole_ButARealHyphenStays()
    {
        string tidy = OapenLibrary.Tidy("A well-known infor-\nmation desk, a well-\nknown one, Kirchen-\nund Staatsrecht.\f2 Next");
        Assert.Equal("A well-known information desk, a well-known one, Kirchen-\nund Staatsrecht.\n\n2 Next", tidy);
    }

    [Fact]
    public void ATextWithoutBlankLines_GetsParagraphs_AndKeepsEveryWord()
    {
        string text = Lines(200);
        string tidy = OapenLibrary.Tidy(text);
        Assert.All(tidy.Split("\n\n"), p => Assert.InRange(p.Length, 1, 2600));
        Assert.Equal(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), tidy.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("Publication licence: http://creativecommons.org/licenses/by-nc-sa/3.0/", "licence CC BY-NC-SA 3.0")]
    [InlineData("Publication licence: https://creativecommons.org/publicdomain/zero/1.0/", "licence CC0")]
    [InlineData("Publication licence: All rights reserved", "licence: All rights reserved")]
    [InlineData("", "licence not stated")]
    public void TheLicence_IsShownInWords(string note, string expected) => Assert.Equal(expected, OapenLibrary.Licence(note));

    private OapenLibrary Library() => new(_root, (address, _) =>
    {
        _requests.Add(address);
        return Task.FromResult(_site[address]());
    }, TimeSpan.Zero);

    private async Task<BookHit> Tides() =>
        Assert.Single(await Library().SearchAsync(new([], ["harbours tides"], "en"), 3, default));

    private static string Oai(string id) =>
        "https://library.oapen.org/oai/request?verb=GetRecord&metadataPrefix=xoai&identifier=oai:library.oapen.org:20.500.12657/" + id;

    private static string Lines(int count) =>
        string.Join('\n', Enumerable.Range(1, count).Select(i => $"Line {i} tells of the light on the water{(i % 4 == 0 ? "." : " and")}"));

    private static string Row(string title, string url, string author, string id, string licence, string publisher, string editor) =>
        $"{title}\t{url}\t{author}\t20.500.12657/{id}\tPublication licence: https://creativecommons.org/licenses/{licence}\t{publisher}\t2020\t{editor}";

    private static byte[] Record(string role, string[] people, string pdf, long size, string? text)
    {
        static string Bundle(string name, string url, long size) =>
            $"<element name=\"bundle\"><field name=\"name\">{name}</field><element name=\"bitstreams\"><element name=\"bitstream\">" +
            $"<field name=\"size\">{size}</field><field name=\"url\">{url}</field></element></element></element>";
        return Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OAI-PMH xmlns=\"http://www.openarchives.org/OAI/2.0/\"><metadata xmlns=\"http://www.lyncode.com/xoai\">" +
            $"<element name=\"dc\"><element name=\"contributor\"><element name=\"{role}\"><element name=\"none\">" +
            string.Concat(people.Select(p => $"<field name=\"value\">{p}</field><field name=\"authority\">x</field>")) +
            "</element></element></element></element><element name=\"bundles\">" +
            Bundle("THUMBNAIL", pdf + ".jpg", 5) + Bundle("ORIGINAL", pdf, size) + (text is null ? "" : Bundle("TEXT", text, 5)) +
            "</element></metadata></OAI-PMH>");
    }
}
