using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Folio.App.Search;

namespace Folio.Tests.Search;

/// <summary>The public domain books of DBNL, with an invented list and zip file. Nothing here uses the network.</summary>
public sealed class DbnlLibraryTests : IDisposable
{
    private const string List =
        "\nsep=|\nti_id|titel|vols|jaar|druk|voornaam|voorvoegsel|achternaam|url|text_url|genre|\n" +
        "\"jans001groo01\"|\"De groote \"\"Nederlandsche\"\" lamp | een verhaal\"||\"1860-1870\"|\"3de druk\"|\"P.\"|\"van der\"|\"Jansen\"|\"https://dbnl.org/tekst/jans001groo01_01\"||\"proza\"|\n" +
        "\"jans001groo01\"|\"De groote \"\"Nederlandsche\"\" lamp | een verhaal\"||\"1860-1870\"|\"3de druk\"|\"P.\"|\"van der\"|\"Jansen\"|\"https://dbnl.org/tekst/jans001groo01_01\"||\"jeugdliteratuur\"|\n" +
        "\"_lam001lamp01\"|\"Het lampenblad. Jaargang 1\"||\"1850\"|\"?\"|||\"[tijdschrift] Lampenblad, Het\"|\"https://elsewhere.example/x\"||\"proza\"|\n" +
        "\"_lie001lied01\"|\"Lied van den visscher\"||\"1799\"|\"1ste druk\"|\"Anoniem\"||\"Lied van den visscher\"|\"https://dbnl.org/tekst/_lie001lied01_01\"||\"poëzie\"|\n" +
        "\"geen001text01\"|\"Een lamp zonder tekst\"||\"1801\"|\"1ste druk\"|\"A.\"||\"Geen\"|\"https://dbnl.org/tekst/geen001text01_01\"||\"proza\"|\n";

    private const string Book = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE TEI.2 PUBLIC "-//DBNL//DTD TEI.2 XML//NL" "https://www.dbnl.org/xml/dtd/teixlite.dtd">
        <TEI.2><teiHeader><fileDesc><titleStmt><title type="main">De lamp</title><author>Piet van der Jansen</author>
        <editor role="translator">Anna
          Vertaler</editor><editor role="translator"></editor></titleStmt>
        <editionStmt><edition>Dit bestand biedt een diplomatische weergave.</edition></editionStmt></fileDesc></teiHeader>
        <text><interpGrp><interp type="primair" value="x"/></interpGrp><body>
        <cf><div type="chapter"><pb n="I"/><p>DE LAMP</p><p>&nbsp;</p></div></cf>
        <div type="chapter"><head rend="h3">Eerste <hi rend="sc">deel</hi></head>
        <p>De koninginne der Adria-<pb n="2"/>tische zee sprak oud-
        <pb n="3"/>
        Hollandsch<note n="1" place="foot">Dat deed zij <hi rend="i">vaak</hi>.
        <p>En graag.</p></note> &amp; stal
        <pb n="4"/>
        een ijzeren lamp.</p>
        <!-- <p>Niet voor lezers</p> -->
        <p><figure><p><xptr to="ill01.gif"/></p></figure></p>
        <lg type="poem"><l>Een moolnaar,</l>
        <l rend="; 1tab">In stad,</l>
        <l>&nbsp;</l>
        <l>Die 't had.</l></lg>
        <table><row><cell>Lamp</cell><cell>1</cell></row><row><cell>Olie</cell><cell>2</cell></row></table>
        </div></body></text>
        </TEI.2>
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("Folio-dbnl-").FullName;
    private readonly List<string> _downloads = [];
    private readonly byte[] _zip = Zip(
        ("_lie001lied01", Book.Replace("Piet van der Jansen", "")), ("jans001groo01", Book), ("_lam001lamp01", Book),
        // In the zip file, but not in the list.
        ("priv001lamp01", Book));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task ABook_IsFoundInTheList_AndReadAloneFromTheZipFile()
    {
        DbnlLibrary library = Library();
        BookHit hit = Assert.Single(await library.SearchAsync(Wish("Jansen", "Nederlandse grote lamp"), 3, default));
        Assert.Equal(new BookHit("jans001groo01", "De groote \"Nederlandsche\" lamp | een verhaal", "P. van der Jansen", "nl",
            "https://dbnl.org/tekst/jans001groo01_01"), hit);

        BookText text = (await library.ReadAsync(hit, default))!;
        Assert.Equal(("Piet van der Jansen", "Anna Vertaler", "3de druk, 1860-1870"), (text.Author, text.Translator, text.Edition));
        Assert.Equal(
            "DE LAMP\n\nEerste deel\n\nDe koninginne der Adriatische zee sprak oud- Hollandsch & stal een ijzeren lamp.\n\n" +
            "[Note: Dat deed zij vaak.\n\nEn graag.]\n\nEen moolnaar,\nIn stad,\n\nDie 't had.\n\nLamp 1\nOlie 2", text.Body);

        // Three requests, no search words in them, and none to dbnl.org. After that, everything is on this computer.
        Assert.Equal(3, _downloads.Count);
        Assert.All(_downloads, d => Assert.StartsWith("https://huggingface.co/", d));
        Assert.All(_downloads.Where(d => d.Contains(".zip")), d => Assert.Contains("bytes=", d));
        await library.ReadAsync(hit, default);
        Assert.Equal(3, _downloads.Count);
    }

    [Fact]
    public async Task OnlyTitlesOnTheList_AreRead()
    {
        DbnlLibrary library = Library();
        Assert.Null(await library.ReadAsync(new BookHit("priv001lamp01", "", "", "", ""), default));
        Assert.Null(await library.ReadAsync(new BookHit("geen001text01", "", "", "", ""), default));
        Assert.Null(await library.ReadAsync(new BookHit(@"..\settings", "", "", "", ""), default));
        Assert.Empty(await library.SearchAsync(Wish("", "Een lamp zonder tekst"), 3, default));

        BookHit magazine = Assert.Single(await library.SearchAsync(new([], ["lampenblad jaargang"], "nl"), 3, default));
        Assert.Equal(("tijdschrift", "https://www.dbnl.org/tekst/_lam001lamp01_01/"), (magazine.Authors, magazine.Url));
        Assert.Equal("1850", (await library.ReadAsync(magazine, default))!.Edition);
        BookHit song = Assert.Single(await library.SearchAsync(Wish("", "Lied van de visser"), 3, default));
        Assert.Equal("Anoniem", (await library.ReadAsync(song, default))!.Author);
    }

    [Fact]
    public async Task ProblemsAreSaidHonestly_AndDamagedFilesAreFetchedAgain()
    {
        var offline = new DbnlLibrary(_folder, (_, _, _) => throw new HttpRequestException("503"));
        Assert.Contains("huggingface.co", (await Assert.ThrowsAsync<IOException>(() => offline.SearchAsync(Wish("", "lamp"), 3, default))).Message);
        var other = new DbnlLibrary(_folder, (_, _, _) => Task.FromResult(Encoding.UTF8.GetBytes("<html>")));
        await Assert.ThrowsAsync<InvalidDataException>(() => other.SearchAsync(Wish("", "lamp"), 3, default));
        Assert.Empty(Directory.GetFiles(_folder));

        await Library().SearchAsync(Wish("", "lamp"), 3, default);
        string copy = Directory.CreateDirectory(Path.Combine(_folder, "copy")).FullName;
        foreach (string file in Directory.GetFiles(_folder))
        {
            File.WriteAllText(Path.Combine(copy, Path.GetFileName(file)), "damaged");
        }

        Assert.NotEmpty(await Library(copy).SearchAsync(Wish("Jansen", "De groote lamp"), 3, default));

        // Half a book is no book.
        var half = new DbnlLibrary(_folder, (_, part, _) => Task.FromResult(Part(part)[..60]));
        await Assert.ThrowsAsync<InvalidDataException>(() => half.ReadAsync(new BookHit("jans001groo01", "", "", "", ""), default));
        Assert.False(Directory.Exists(Path.Combine(_folder, "texts")));
    }

    [Theory]
    [InlineData("Aardige vermaakelyke vertellingen", "Aardige vermakelijke vertellingen")]
    [InlineData("De groote Nederlandsche visschen", "De grote Nederlandse vissen")]
    [InlineData("Historie der menschen, zeer schoon", "Historie der mensen, zeer schoon")]
    [InlineData("Het huys van den jongen jaer", "Het huis van den jongen jaar")]
    [InlineData("Philosophische gheschriften, thans", "Filosofische geschriften, tans")]
    public void OldAndNewSpelling_CompareAsTheSame(string old, string now) =>
        Assert.Equal(DbnlLibrary.ModernSpelling(now), DbnlLibrary.ModernSpelling(old));

    private static BookSearch Wish(string author, string title) => new([new BookWish(author, title, "")], [], "nl");

    private DbnlLibrary Library(string? folder = null) => new(folder ?? _folder, (address, part, _) =>
    {
        _downloads.Add($"{address} {part}");
        return Task.FromResult(address.EndsWith(".csv") ? Encoding.UTF8.GetBytes(List) : Part(part));
    });

    private byte[] Part(RangeHeaderValue? part)
    {
        RangeItemHeaderValue range = part!.Ranges.Single();
        return range.From is { } from
            ? _zip[(int)from..(int)Math.Min(_zip.Length, range.To!.Value + 1)]
            : _zip[^(int)Math.Min(_zip.Length, range.To!.Value)..];
    }

    private static byte[] Zip(params (string Id, string Text)[] books)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (id, text) in books)
            {
                using var writer = new StreamWriter(zip.CreateEntry(id + "_01.xml").Open());
                writer.Write(text);
            }
        }

        return file.ToArray();
    }
}
