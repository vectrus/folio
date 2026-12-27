using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Ingest;

namespace Folio.App.Search;

/// <param name="Offset">Where the text starts in the zip file.</param>
internal sealed record DbnlBook(string Id, string Title, string Authors, string Subjects, string Edition, string Url, long Offset, int Packed, int Size);

/// <summary>
/// Dutch books and magazines from the public domain collection of DBNL. The robots.txt of dbnl.org closes that site,
/// this collection included, to programs. So Folio never asks dbnl.org for anything. It reads a copy of the
/// list and the zip file of DBNL on Hugging Face, which is open to programs, and takes one book at a time out of the
/// zip file. No search words are sent. See https://www.dbnl.org/letterkunde/pd/.
/// </summary>
/// <param name="download">Gets an address, or only the given part of it.</param>
public sealed class DbnlLibrary(string folder, Func<string, RangeHeaderValue?, CancellationToken, Task<byte[]>> download) : IBookSource
{
    // One fixed version, so the places in the zip file stay right.
    private const string Version = "ebfbb904cb2890d79df667a9493c93dc26cfed1b";
    private const string Copy = "https://huggingface.co/datasets/jvdgoltz/dbnl.org-dutch-public-domain/resolve/" + Version + "/origin/";
    public const string ListAddress = Copy + "titels_pd.csv";
    public const string ZipAddress = Copy + "xml_pd.zip";
    private const int DirectoryRoom = 400_000;
    private const int MaxDownload = 30_000_000;
    private const int MaxText = 60_000_000;
    private const int BooksKept = 60;

    /// <summary>In the zip file of 2024, but not on the list that DBNL gives now (checked on 2026-12-27).</summary>
    private static readonly HashSet<string> NoLongerListed = ["_sta001stat02", "bred001spaa09", "schn017aand01"];
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly HttpClient Http = CreateClient();
    private static (string Folder, IReadOnlyDictionary<string, DbnlBook> Books)? _loaded;

    public string Name => "DBNL";

    public string RightsNote =>
        "Public domain in the Netherlands according to DBNL: free of copyright, for any purpose. Folio read it in a copy of DBNL's collection from 2024.";

    public string SearchStatus => "Looking in the public domain books of DBNL. The first time, Folio downloads the list (3 MB)…";

    public static DbnlLibrary Create() => new(Path.Combine(AppSettings.SettingsDirectory, "dbnl"), DownloadAsync);

    public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
    {
        IReadOnlyDictionary<string, DbnlBook> books = await LoadAsync(cancellation);
        return await Task.Run(
            () =>
            {
                var modern = new BookSearch(
                    search.Wishes.Select(w => new BookWish(ModernSpelling(w.Author), ModernSpelling(w.Title), w.Words)).ToList(),
                    search.Queries.Select(ModernSpelling).ToList(), search.Language);
                return BookSources.Rank(
                        books.Values, b => (ModernSpelling(b.Title), ModernSpelling(b.Authors), ModernSpelling(b.Subjects), "nl"), modern, count)
                    .Select(b => new BookHit(b.Id, b.Title, b.Authors, "nl", b.Url)).ToList();
            },
            cancellation);
    }

    /// <summary>The text of a book. Null for a book that is not in the public domain list.</summary>
    public async Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation)
    {
        if (!(await LoadAsync(cancellation)).TryGetValue(book.Id, out DbnlBook? entry))
        {
            return null;
        }

        string path = Path.Combine(folder, "texts", entry.Id + ".xml");
        await OneAtATime.WaitAsync(cancellation);
        try
        {
            if (File.Exists(path))
            {
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
                return Parse(book, entry.Edition, await File.ReadAllTextAsync(path, cancellation));
            }

            // The header before the text differs a little in length, so ask for some room.
            byte[] part = await GetAsync(ZipAddress, new RangeHeaderValue(entry.Offset, entry.Offset + entry.Packed + 1_000), cancellation);
            string xml = await Task.Run(() => Unpack(part, entry), cancellation);
            BookText? text = Parse(book, entry.Edition, xml);
            if (text is not null)
            {
                AtomicFile.WriteAllText(path, xml);
                ForgetOldTexts();
            }

            return text;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private void ForgetOldTexts()
    {
        foreach (FileInfo old in new DirectoryInfo(Path.Combine(folder, "texts")).GetFiles("*.xml")
                     .OrderByDescending(f => f.LastAccessTimeUtc).Skip(BooksKept))
        {
            old.Delete();
        }
    }

    private async Task<byte[]> GetAsync(string address, RangeHeaderValue? part, CancellationToken cancellation)
    {
        try
        {
            return await download(address, part, cancellation);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new IOException("huggingface.co, which has the copy that Folio reads, did not give the file. Try again later. " + ex.Message, ex);
        }
    }

    // ---- The list and the zip file ----

    private async Task<IReadOnlyDictionary<string, DbnlBook>> LoadAsync(CancellationToken cancellation)
    {
        await OneAtATime.WaitAsync(cancellation);
        try
        {
            if (_loaded is { } loaded && loaded.Folder == folder)
            {
                return loaded.Books;
            }

            // The version is in the name: another version is another file, and this one never gets old.
            byte[] list = await KeptAsync($"titels_pd.{Version[..8]}.csv", ListAddress, null, f => ParseList(f).Count > 0, cancellation);
            byte[] end = await KeptAsync(
                $"xml_pd.{Version[..8]}.directory", ZipAddress, new RangeHeaderValue(null, DirectoryRoom), f => ParseDirectory(f).Count > 0, cancellation);
            IReadOnlyDictionary<string, DbnlBook> books = await Task.Run(() => Join(ParseList(list), ParseDirectory(end)), cancellation);
            _loaded = (folder, books);
            return books;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<byte[]> KeptAsync(
        string name, string address, RangeHeaderValue? part, Func<byte[], bool> isRight, CancellationToken cancellation)
    {
        string path = Path.Combine(folder, name);
        if (File.Exists(path) && await File.ReadAllBytesAsync(path, cancellation) is var kept && isRight(kept))
        {
            return kept;
        }

        byte[] file = await GetAsync(address, part, cancellation);
        if (!isRight(file))
        {
            throw new InvalidDataException("The list of DBNL books has another form than Folio expects. A newer Folio may read it.");
        }

        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(path + ".new", file, cancellation);
        File.Move(path + ".new", path, overwrite: true);
        return file;
    }

    /// <summary>Only a title that the public domain list names, and that has a text, can be found and read.</summary>
    private static IReadOnlyDictionary<string, DbnlBook> Join(
        IReadOnlyList<DbnlBook> list, IReadOnlyDictionary<string, (long Offset, int Packed, int Size)> files) =>
        list.Where(b => files.ContainsKey(b.Id) && !NoLongerListed.Contains(b.Id))
            .Select(b => b with { Offset = files[b.Id].Offset, Packed = files[b.Id].Packed, Size = files[b.Id].Size })
            .ToDictionary(b => b.Id);

    /// <summary>One line for each title and genre, with | between the cells. A title with two genres has two lines.</summary>
    internal static IReadOnlyList<DbnlBook> ParseList(byte[] csv)
    {
        Dictionary<string, int>? columns = null;
        var rows = new List<(string Id, string Title, string Author, string Genre, string Edition, string Url)>();
        foreach (string line in Encoding.UTF8.GetString(csv).Split('\n'))
        {
            string[] cells = Regex.Matches(line.TrimEnd('\r'), @"(?:^|\|)(?:""((?:[^""]|"""")*)""|([^|]*))")
                .Select(m => (m.Groups[1].Success ? m.Groups[1].Value.Replace("\"\"", "\"") : m.Groups[2].Value).Trim()).ToArray();
            if (columns is null)
            {
                if (cells.Contains("ti_id"))
                {
                    columns = cells.Select((name, place) => (name, place)).DistinctBy(c => c.name).ToDictionary(c => c.name, c => c.place);
                    if (!new[] { "titel", "jaar", "druk", "voornaam", "voorvoegsel", "achternaam", "genre", "url" }.All(columns.ContainsKey))
                    {
                        return [];
                    }
                }

                continue;
            }

            string Cell(string name) => columns[name] < cells.Length ? cells[columns[name]] : string.Empty;
            if (!Regex.IsMatch(Cell("ti_id"), @"^\w{5,40}$"))
            {
                continue;
            }

            // A text without an author, and a magazine, have their own title in the place of a name.
            string family = Cell("achternaam");
            string author = Cell("voornaam") == "Anoniem" ? "Anoniem"
                : family.StartsWith("[tijdschrift]", StringComparison.Ordinal) ? "tijdschrift"
                : string.Join(' ', new[] { Cell("voornaam"), Cell("voorvoegsel"), family }.Where(p => p.Length > 0));
            string url = Cell("url");
            rows.Add((Cell("ti_id"), Cell("titel"), author, Cell("genre"),
                string.Join(", ", new[] { Cell("druk"), Cell("jaar") }.Where(p => p.Length > 1)),
                url.StartsWith("https://dbnl.org/", StringComparison.Ordinal) ? url : $"https://www.dbnl.org/tekst/{Cell("ti_id")}_01/"));
        }

        return rows.GroupBy(r => r.Id).Select(g => new DbnlBook(
            g.Key, g.First().Title, string.Join("; ", g.Select(r => r.Author).Distinct()), string.Join("; ", g.Select(r => r.Genre).Distinct()),
            g.First().Edition, g.First().Url, 0, 0, 0)).ToList();
    }

    /// <summary>The list of files at the end of a zip file, from the last part of that zip file. Empty when it is not there.</summary>
    internal static IReadOnlyDictionary<string, (long Offset, int Packed, int Size)> ParseDirectory(ReadOnlySpan<byte> end)
    {
        var files = new Dictionary<string, (long, int, int)>();
        int last = end.LastIndexOf("PK\u0005\u0006"u8);
        if (last < 0 || last + 22 > end.Length)
        {
            return files;
        }

        long length = BinaryPrimitives.ReadUInt32LittleEndian(end[(last + 12)..]);
        if (length > last)
        {
            return files;
        }

        ReadOnlySpan<byte> rest = end[(last - (int)length)..last];
        while (rest.Length >= 46 && rest.StartsWith("PK\u0001\u0002"u8))
        {
            int name = BinaryPrimitives.ReadUInt16LittleEndian(rest[28..]);
            int whole = 46 + name + BinaryPrimitives.ReadUInt16LittleEndian(rest[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(rest[32..]);
            if (whole > rest.Length)
            {
                break;
            }

            uint packed = BinaryPrimitives.ReadUInt32LittleEndian(rest[20..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(rest[24..]);
            string file = Encoding.UTF8.GetString(rest.Slice(46, name));
            if (file.EndsWith("_01.xml", StringComparison.Ordinal) && packed <= MaxDownload - 1_001 && size <= MaxText)
            {
                files[file[..^"_01.xml".Length]] = (BinaryPrimitives.ReadUInt32LittleEndian(rest[42..]), (int)packed, (int)size);
            }

            rest = rest[whole..];
        }

        return files;
    }

    private static string Unpack(byte[] part, DbnlBook book)
    {
        byte[] name = Encoding.UTF8.GetBytes(book.Id + "_01.xml");
        if (part.Length > 30 + name.Length && part.AsSpan().StartsWith("PK\u0003\u0004"u8) && part.AsSpan(30).StartsWith(name))
        {
            int start = 30 + BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(28));
            if (start + book.Packed <= part.Length)
            {
                var packed = new MemoryStream(part, start, book.Packed);
                using Stream open = BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(8)) == 0 ? packed : new DeflateStream(packed, CompressionMode.Decompress);
                var text = new byte[book.Size];
                if (open.ReadAtLeast(text, text.Length, throwOnEndOfStream: false) == text.Length)
                {
                    return Encoding.UTF8.GetString(text).TrimStart('\uFEFF');
                }
            }
        }

        throw new InvalidDataException($"The file with \"{book.Title}\" came in incomplete. Try again later.");
    }

    // ---- The text ----

    /// <summary>
    /// The book from its TEI file, without the header that DBNL wrote. Read tag by tag: the files use entities from a
    /// DTD on dbnl.org, so an XML reader would stop at them.
    /// </summary>
    internal static BookText? Parse(BookHit book, string edition, string xml)
    {
        xml = Regex.Replace(xml, "<!--.*?-->", string.Empty, RegexOptions.Singleline);
        int headEnd = xml.IndexOf("</teiHeader>", StringComparison.Ordinal);
        int start = headEnd < 0 ? -1 : xml.IndexOf("<text", headEnd, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        string body = PlainText(xml[start..]);
        if (body.Length == 0)
        {
            return null;
        }

        Match titles = Regex.Match(xml[..headEnd], "<titleStmt>.*?</titleStmt>", RegexOptions.Singleline);
        string Names(string tag, string end) => string.Join("; ", Regex.Matches(titles.Value, $"<{tag}>(.*?)</{end}>", RegexOptions.Singleline)
            .Select(m => Regex.Replace(PlainText(m.Groups[1].Value), @"\s+", " ")).Where(n => n.Length > 0).Distinct());
        string author = Names("author[^>]*", "author");
        return new BookText(
            book, author.Length > 0 ? author : book.Authors, Names("editor[^>]*role=\"translator\"[^>]*", "editor"), edition, body);
    }

    private static string PlainText(string xml)
    {
        xml = Regex.Replace(xml, @"<interpGrp\b.*?</interpGrp>", string.Empty, RegexOptions.Singleline);
        // A word that runs on over the end of a page is one word again. "oud-Hollandsch" keeps its hyphen.
        xml = Regex.Replace(xml, @"(?<=\p{L})-\s*(?:<pb\b[^>]*>\s*)+(?=\p{Ll})", string.Empty);
        var text = new StringBuilder(xml.Length);
        var outside = new Stack<StringBuilder>();
        var notes = new StringBuilder();
        foreach (Match token in Regex.Matches(xml, @"<(/?)([\w.:-]+)[^>]*>|[^<]+|<"))
        {
            if (!token.Groups[2].Success)
            {
                text.Append(Regex.Replace(WebUtility.HtmlDecode(token.Value), @"\s+", " "));
                continue;
            }

            bool closes = token.Groups[1].Length > 0;
            switch (token.Groups[2].Value)
            {
                // A note stands in the middle of its sentence. It moves to below the paragraph, so the sentence stays whole.
                case "note" when closes && outside.Count > 0:
                    string note = text.ToString().Trim();
                    text = outside.Pop();
                    if (note.Length > 0)
                    {
                        notes.Append("\n\n[Note: ").Append(note).Append(']');
                    }

                    break;
                case "note" when !closes && !token.Value.EndsWith("/>", StringComparison.Ordinal):
                    outside.Push(text);
                    text = new StringBuilder();
                    break;
                case "p" or "head" or "lg" or "div" or "table" or "list" or "figure" or "q" or "sp" or "speaker" or "stage":
                    if (closes && outside.Count == 0 && token.Groups[2].Value is not ("figure" or "q"))
                    {
                        text.Append(notes);
                        notes.Clear();
                    }

                    text.Append("\n\n");
                    break;
                case "l" or "row" or "item" or "lb" when closes || token.Groups[2].Value == "lb":
                    text.Append('\n');
                    break;
                case "pb" or "cell":
                    text.Append(' ');
                    break;
            }
        }

        while (outside.Count > 0)
        {
            text = outside.Pop().Append(' ').Append(text);
        }

        string plain = Regex.Replace(text.Append(notes).ToString(), " {2,}", " ");
        return Regex.Replace(Regex.Replace(plain, @" ?\n ?", "\n"), @"\n{3,}", "\n\n").Trim();
    }

    /// <summary>
    /// Rough, and only for the comparison of titles: "Nederlandsche" and "Nederlandse", "groote" and "grote",
    /// "vermaakelyke" and "vermakelijke" become the same. It is used on both sides, so a wrong form does no harm.
    /// </summary>
    internal static string ModernSpelling(string text)
    {
        text = text.ToLowerInvariant().Replace("ae", "aa").Replace("uy", "ui").Replace("ey", "ei").Replace("y", "ij")
            .Replace("gh", "g").Replace("ck", "k").Replace("ph", "f").Replace("th", "t");
        text = Regex.Replace(text, @"(?<=\p{L}{2})s?sch(?=(?:e[nr]?)?\b)", m => m.Length == 4 ? "ss" : "s");
        return Regex.Replace(text, @"([aeou])\1(?=[bcdfghjklmnpqrstvwxz][aeiou])", "$1");
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(PublicNetworkHandler.Create()) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = MaxDownload };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ScholarlySearch.UserAgent);
        return http;
    }

    private static async Task<byte[]> DownloadAsync(string address, RangeHeaderValue? part, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (part is not null)
        {
            request.Headers.Range = part;
            request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        }

        using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        response.EnsureSuccessStatusCode();
        if (part is not null && response.StatusCode != HttpStatusCode.PartialContent)
        {
            // Otherwise the whole zip file of 666 MB would come in.
            throw new HttpRequestException("It offered the whole file instead of one book.");
        }

        return await response.Content.ReadAsByteArrayAsync(cancellation);
    }
}
