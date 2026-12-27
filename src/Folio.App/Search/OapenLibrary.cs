using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Folio.App.Ingest;

namespace Folio.App.Search;

/// <param name="Id">The handle, such as "20.500.12657/25287".</param>
internal sealed record OapenBook(string Id, string Title, string Author, string Publisher, string Year, string Licence, string Pdf);

/// <summary>
/// Scholarly books from OAPEN. Its REST search refuses unknown computers and its pages check for robots, but it
/// gives the catalogue to everybody as a file (CC0) and has an OAI address for programs. So Folio searches the
/// catalogue on this computer, asks the OAI record where the text of a chosen book is, and reads that.
/// No search words are sent. See https://oapen.org/article/metadata.
/// </summary>
/// <param name="pause">The time between two requests to the library. Its robots.txt asks for ten seconds.</param>
public sealed class OapenLibrary(string folder, Func<string, CancellationToken, Task<byte[]>> download, TimeSpan pause) : IBookSource
{
    public const string CatalogAddress = "https://memo.oapen.org/file/oapen/OAPENLibrary_KBART_books.tsv";
    private const string Site = "https://library.oapen.org/";
    private const int MaxDownload = 40_000_000;
    private const int BooksKept = 60;

    /// <summary>Each book takes two requests with a pause between them, and the person waits for it.</summary>
    private const int BooksPerSearch = 2;

    private static readonly TimeSpan CatalogAge = TimeSpan.FromDays(30);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly HttpClient Http = CreateClient();
    private static DateTime _lastRequest;
    private static (string Path, DateTime Stamp, IReadOnlyList<OapenBook> Books)? _loaded;

    public string Name => "OAPEN";

    public string RightsNote =>
        "Free to read, but the licence differs per book and is shown with it. A short quote with its source is the safe use.";

    public string SearchStatus =>
        "Looking in the catalogue of OAPEN. The first time, Folio downloads it (up to 20 MB). A new book can take a minute, because OAPEN is slow and asks programs to wait…";

    public static OapenLibrary Create() =>
        new(Path.Combine(AppSettings.SettingsDirectory, "oapen"), DownloadAsync, TimeSpan.FromSeconds(10));

    public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
    {
        IReadOnlyList<OapenBook> catalog = await LoadCatalogAsync(cancellation);
        return await Task.Run(
            () => BookSources.Rank(catalog, b => (b.Title, b.Author, string.Empty, string.Empty), search, Math.Min(count, BooksPerSearch))
                .Select(b => new BookHit(b.Id, b.Title, b.Author, string.Empty, PageOf(b.Id)))
                .ToList(),
            cancellation);
    }

    /// <summary>The text of a book. Null when its file is too large, or holds only pictures of pages.</summary>
    public async Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation)
    {
        if ((await LoadCatalogAsync(cancellation)).FirstOrDefault(b => b.Id == book.Id) is not { } entry)
        {
            return null;
        }

        string path = Path.Combine(folder, "texts", book.Id.Replace('/', '_') + ".txt");
        await OneAtATime.WaitAsync(cancellation);
        try
        {
            string saved;
            if (File.Exists(path))
            {
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
                saved = await File.ReadAllTextAsync(path, cancellation);
            }
            else
            {
                var (authors, body) = await FetchAsync(entry, cancellation);
                if (PdfTextExtractor.CountNonWhitespace(body) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars)
                {
                    return null;
                }

                // The catalogue has only the first author, so the names from the record are kept with the text.
                saved = authors + "\n" + body;
                AtomicFile.WriteAllText(path, saved);
                ForgetOldTexts();
            }

            int line = saved.IndexOf('\n');
            string edition = string.Join(", ", new[] { entry.Publisher, entry.Year, entry.Licence }.Where(p => p.Length > 0));
            return new BookText(book, saved[..line], string.Empty, edition, saved[(line + 1)..]);
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellation))
        {
            CrashLog.Write("OapenLibrary.ReadAsync", ex);
            throw new IOException($"OAPEN has \"{entry.Title}\" but did not give the text to Folio. You can read it at {PageOf(entry.Id)}", ex);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<(string Authors, string Body)> FetchAsync(OapenBook book, CancellationToken cancellation)
    {
        var (authors, text, pdf, pdfSize) = (ReadableName(book.Author), string.Empty, book.Pdf, 0L);
        try
        {
            byte[] record = await RequestAsync(
                $"{Site}oai/request?verb=GetRecord&metadataPrefix=xoai&identifier=oai:library.oapen.org:{book.Id}", cancellation);
            var found = ParseRecord(record);
            text = found.Text;
            authors = found.Authors.Length > 0 ? found.Authors : authors;
            (pdf, pdfSize) = found.Pdf.Length > 0 ? (found.Pdf, found.PdfSize) : (pdf, 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Xml.XmlException)
        {
            // The catalogue still knows the PDF.
            CrashLog.Write("OapenLibrary.FetchAsync", ex);
        }

        if (text.Length > 0)
        {
            try
            {
                return (authors, Tidy(Encoding.UTF8.GetString(await RequestAsync(Direct(text), cancellation))));
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                CrashLog.Write("OapenLibrary.FetchAsync", ex);
            }
        }

        if (pdfSize > MaxDownload)
        {
            return (authors, string.Empty);
        }

        byte[] file = await RequestAsync(Direct(pdf), cancellation);
        return (authors, await Task.Run(() => ExtractPdf(file), cancellation));
    }

    /// <summary>The address in the lists leads to this one. Asking for it at once saves the busy server a request.</summary>
    private static string Direct(string address) =>
        Regex.Replace(address, @"/bitstream/([\d.]+/\d+)/(\d+)/([^/?]+)$", "/bitstream/handle/$1/$3?sequence=$2");

    private static string ExtractPdf(byte[] file)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"folio-oapen-{Guid.NewGuid():N}.pdf");
        try
        {
            File.WriteAllBytes(temp, file);
            return PdfTextExtractor.Extract(temp);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write("OapenLibrary.ExtractPdf", ex);
            return string.Empty;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>The file server of OAPEN is often too busy: it is silent or gives an error, and answers a moment later.</summary>
    private async Task<byte[]> RequestAsync(string address, CancellationToken cancellation)
    {
        try
        {
            return await RequestOnceAsync(address, cancellation);
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellation) && ex is not HttpRequestException { StatusCode: < HttpStatusCode.InternalServerError })
        {
            CrashLog.Write("OapenLibrary.RequestAsync, trying once more", ex);
            return await RequestOnceAsync(address, cancellation);
        }
    }

    private async Task<byte[]> RequestOnceAsync(string address, CancellationToken cancellation)
    {
        TimeSpan wait = _lastRequest + pause - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait < pause ? wait : pause, cancellation);
        }

        try
        {
            byte[] file = await download(address, cancellation);
            string start = Encoding.UTF8.GetString(file, 0, Math.Min(file.Length, 200)).TrimStart('\uFEFF', ' ', '\r', '\n');
            // A robot check. It is not for Folio to pass, so there is no second try.
            return Regex.IsMatch(start, @"^<(.*<)?(!doctype )?html", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                ? throw new HttpRequestException("OAPEN sent a web page and not the file: " + address, null, HttpStatusCode.Forbidden)
                : file;
        }
        finally
        {
            _lastRequest = DateTime.UtcNow;
        }
    }

    /// <summary>A refusal, a broken connection, or a time limit. Not a person who stops the search.</summary>
    private static bool IsNoAnswer(Exception ex, CancellationToken cancellation) =>
        !cancellation.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException;

    private void ForgetOldTexts()
    {
        foreach (FileInfo old in new DirectoryInfo(Path.Combine(folder, "texts")).GetFiles("*.txt")
                     .OrderByDescending(f => f.LastAccessTimeUtc).Skip(BooksKept))
        {
            old.Delete();
        }
    }

    private static string PageOf(string id) => Site + "handle/" + id;

    /// <summary>The full list of authors and the files of a book, from its OAI record in the xoai form.</summary>
    internal static (string Authors, string Text, string Pdf, long PdfSize) ParseRecord(byte[] xml)
    {
        XDocument record = XDocument.Load(new MemoryStream(xml));
        static bool Named(XElement e, string kind, string name) => e.Name.LocalName == kind && (string?)e.Attribute("name") == name;
        static string Field(XElement e, string name) => e.Elements().FirstOrDefault(f => Named(f, "field", name))?.Value.Trim() ?? string.Empty;

        List<string> People(string role) => record.Descendants().Where(e => Named(e, "element", "contributor"))
            .Elements().Where(e => Named(e, "element", role))
            .Descendants().Where(e => Named(e, "field", "value")).Select(e => ReadableName(e.Value)).Where(n => n.Length > 0).Distinct().ToList();

        (string Url, long Size) FileIn(string bundle, string ending) => record.Descendants()
            .Where(e => Named(e, "element", "bundle") && Field(e, "name") == bundle)
            .Descendants().Where(e => Named(e, "element", "bitstream"))
            .Select(e => (Url: Field(e, "url"), Size: long.TryParse(Field(e, "size"), out long size) ? size : 0))
            .FirstOrDefault(f => f.Url.StartsWith(Site, StringComparison.Ordinal) && f.Url.EndsWith(ending, StringComparison.OrdinalIgnoreCase), (string.Empty, 0));

        List<string> authors = People("author");
        List<string> editors = authors.Count > 0 ? [] : People("editor");
        List<string> people = authors.Count > 0 ? authors : editors;
        string names = string.Join(", ", people.Take(3)) + (people.Count > 3 ? " and others" : string.Empty);
        var (pdf, pdfSize) = FileIn("ORIGINAL", ".pdf");
        return (names + (editors.Count > 0 ? editors.Count > 1 ? " (eds.)" : " (ed.)" : string.Empty), FileIn("TEXT", ".pdf.txt").Url, pdf, pdfSize);
    }

    /// <summary>"Laube, Martin (ed.)" becomes "Martin Laube (ed.)".</summary>
    private static string ReadableName(string name) => Regex.Replace(name.Trim(), @"^([^,]+), *([^,(]+?)( \(ed\.\))?$", "$2 $1$3");

    /// <summary>
    /// The text that OAPEN takes from a PDF has a line break after every printed line, no blank lines, and words
    /// that are broken off at the end of a line. Folio picks passages by paragraph and looks up quotes by word.
    /// </summary>
    internal static string Tidy(string text)
    {
        text = Regex.Replace(text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace("\f", "\n\n").Replace("\u00AD\n", "-\n"), @"[ \t]+(?=\n)", string.Empty);
        HashSet<string> hyphened = Regex.Matches(text, @"\p{L}+-\p{L}+").Select(m => m.Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        text = Regex.Replace(text, @"(\p{L}+)-\n(\p{Ll}+)", m =>
        {
            string first = m.Groups[1].Value, second = m.Groups[2].Value;
            // "Kirchen-" before "und" is a whole word: "Kirchen- und Staatsrecht".
            return second is "und" or "oder" or "and" or "or" or "en" or "of" or "et" or "ou" ? m.Value
                : hyphened.Contains($"{first}-{second}".ToLowerInvariant()) ? $"{first}-{second}"
                : first + second;
        });

        var tidy = new StringBuilder(text.Length + 1000);
        int block = 0;
        foreach (string line in text.Split('\n'))
        {
            tidy.Append(line).Append('\n');
            block = line.Length == 0 ? 0 : block + line.Length + 1;
            if (block > 2400 || (block > 900 && Regex.IsMatch(line, @"[.!?][""”’»«‹›)\d]*$")))
            {
                tidy.Append('\n');
                block = 0;
            }
        }

        return Regex.Replace(tidy.ToString(), @"\n{3,}", "\n\n").Trim();
    }

    private async Task<IReadOnlyList<OapenBook>> LoadCatalogAsync(CancellationToken cancellation)
    {
        string path = Path.Combine(folder, "books.tsv");
        await OneAtATime.WaitAsync(cancellation);
        try
        {
            if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > CatalogAge)
            {
                try
                {
                    byte[] file = await download(CatalogAddress, cancellation);
                    if (ParseCatalog(file).Count == 0)
                    {
                        throw new InvalidDataException("The file has another form than expected");
                    }

                    Directory.CreateDirectory(folder);
                    await File.WriteAllBytesAsync(path + ".new", file, cancellation);
                    File.Move(path + ".new", path, overwrite: true);
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    CrashLog.Write("OapenLibrary.LoadCatalogAsync", ex);
                    // An old catalogue lacks only the newest books.
                    if (!File.Exists(path))
                    {
                        throw new IOException($"Folio could not get the catalogue of OAPEN ({ex.Message.TrimEnd('.')}). Try again later, or search at {Site}", ex);
                    }
                }
            }

            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (_loaded is { } loaded && loaded.Path == path && loaded.Stamp == stamp)
            {
                return loaded.Books;
            }

            IReadOnlyList<OapenBook> books = await Task.Run(() => ParseCatalog(File.ReadAllBytes(path)), cancellation);
            _loaded = (path, stamp, books);
            return books;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>KBART: a line for each book, with tabs between the cells and no quotation marks around them.</summary>
    internal static IReadOnlyList<OapenBook> ParseCatalog(byte[] file)
    {
        using var reader = new StreamReader(new MemoryStream(file), Encoding.UTF8);
        string[] header = (reader.ReadLine() ?? string.Empty).Split('\t');
        int[] places = new[] { "publication_title", "title_url", "title_id", "first_author", "first_editor", "publisher_name", "date_monograph_published_print", "notes" }
            .Select(name => Array.IndexOf(header, name)).ToArray();
        var books = new List<OapenBook>();
        while (!places.Contains(-1) && reader.ReadLine() is { } line)
        {
            string[] row = line.Split('\t');
            string Cell(int column) => places[column] < row.Length ? row[places[column]].Trim() : string.Empty;
            // One cell can name a PDF and an EPUB. Without a PDF there is nothing that Folio can read.
            string? pdf = Cell(1).Split("||").Select(a => a.Trim()).FirstOrDefault(
                a => a.StartsWith(Site, StringComparison.Ordinal) && a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            if (pdf is not null && Cell(0).Length > 0 && Regex.IsMatch(Cell(2), @"^[\d.]+/\d+$"))
            {
                string author = Cell(3).Length > 0 ? Cell(3) : Cell(4).Length > 0 ? Cell(4) + " (ed.)" : string.Empty;
                books.Add(new OapenBook(Cell(2), Cell(0).Replace(" : ", ": "), author, Cell(5), Cell(6), Licence(Cell(7)), pdf));
            }
        }

        return books;
    }

    internal static string Licence(string note)
    {
        const string Label = "Publication licence:";
        string text = note.StartsWith(Label, StringComparison.OrdinalIgnoreCase) ? note[Label.Length..].Trim() : string.Empty;
        return Regex.Match(text, @"creativecommons\.org/licenses/([a-z]+(?:-[a-z]+)*)[-/](\d\.\d)", RegexOptions.IgnoreCase) is { Success: true } cc
            ? $"licence CC {cc.Groups[1].Value.ToUpperInvariant()} {cc.Groups[2].Value}"
            : text.Contains("creativecommons.org/publicdomain/zero", StringComparison.OrdinalIgnoreCase) ? "licence CC0"
            : text.Length > 0 ? "licence: " + text : "licence not stated";
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(PublicNetworkHandler.Create()) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ScholarlySearch.UserAgent);
        return http;
    }

    /// <summary>The wait for an answer is shorter than the wait for the rest of a large file.</summary>
    private static async Task<byte[]> DownloadAsync(string address, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        using HttpResponseMessage response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        limit.CancelAfter(TimeSpan.FromSeconds(150));
        await response.Content.LoadIntoBufferAsync(MaxDownload, limit.Token);
        return await response.Content.ReadAsByteArrayAsync(limit.Token);
    }
}
