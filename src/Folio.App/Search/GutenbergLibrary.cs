using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Ingest;

namespace Folio.App.Search;

internal sealed record GutenbergBook(int Id, string Title, string Language, string Authors, string Subjects);

/// <summary>
/// Older books from Project Gutenberg. Its site is for people only and blocks programs, but it gives the
/// catalogue to the public as a file and points programs to mirrors for texts. So Folio downloads the catalogue
/// now and then, searches it on this computer, and reads a chosen book from a mirror. No search words are sent.
/// See https://www.gutenberg.org/policy/robot_access.html.
/// </summary>
public sealed class GutenbergLibrary(string folder, Func<string, CancellationToken, Task<byte[]>> download, TimeSpan pause) : IBookSource
{
    public const string CatalogAddress = "https://www.gutenberg.org/cache/epub/feeds/pg_catalog.csv.gz";
    private const int MaxDownload = 30_000_000;
    private const int BooksKept = 60;
    private static readonly TimeSpan CatalogAge = TimeSpan.FromDays(30);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly HttpClient Http = CreateClient();
    private static (string Path, DateTime Stamp, IReadOnlyList<GutenbergBook> Books)? _loaded;

    public string Name => "Project Gutenberg";

    /// <summary>Public domain in one country is not public domain everywhere.</summary>
    public string RightsNote => "Free of copyright in the USA. Check the law of your own country before you quote a long piece.";

    public string SearchStatus => "Looking in the catalogue of Project Gutenberg. The first time, Folio downloads it (6 MB)…";

    public static GutenbergLibrary Create() =>
        new(Path.Combine(AppSettings.SettingsDirectory, "gutenberg"), DownloadAsync, TimeSpan.FromSeconds(2));

    private static IEnumerable<string> TextAddresses(string id) =>
        [$"https://gutenberg.pglaf.org/cache/epub/{id}/pg{id}.txt", $"https://mirror.cs.odu.edu/gutenberg-epub/{id}/pg{id}.txt"];

    public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
    {
        IReadOnlyList<GutenbergBook> catalog = await LoadCatalogAsync(cancellation);
        return await Task.Run(
            () => BookSources.Rank(catalog, b => (b.Title, b.Authors, b.Subjects, b.Language.Split(';')[0].Trim()), search, count)
                // Project Gutenberg asks to link to this page and not to the file.
                .Select(b => new BookHit(b.Id.ToString(CultureInfo.InvariantCulture), b.Title, b.Authors, b.Language, $"https://www.gutenberg.org/ebooks/{b.Id}"))
                .ToList(),
            cancellation);
    }

    /// <summary>The text of a book. Null when no mirror has it, or when its author still holds the rights.</summary>
    public async Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation)
    {
        string path = Path.Combine(folder, "texts", $"pg{book.Id}.txt");
        if (File.Exists(path))
        {
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return Parse(book, await File.ReadAllTextAsync(path, cancellation));
        }

        await OneAtATime.WaitAsync(cancellation);
        try
        {
            foreach (string address in TextAddresses(book.Id))
            {
                try
                {
                    // The mirrors ask programs to wait between two files.
                    await Task.Delay(pause, cancellation);
                    string text = Encoding.UTF8.GetString(await download(address, cancellation)).TrimStart('\uFEFF');
                    if (Parse(book, text) is not { } parsed)
                    {
                        return null;
                    }

                    AtomicFile.WriteAllText(path, text);
                    ForgetOldTexts();
                    return parsed;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellation.IsCancellationRequested)
                {
                    CrashLog.Write("GutenbergLibrary.ReadAsync", ex);
                }
            }

            return null;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private void ForgetOldTexts()
    {
        foreach (FileInfo old in new DirectoryInfo(Path.Combine(folder, "texts")).GetFiles("pg*.txt")
                     .OrderByDescending(f => f.LastAccessTimeUtc).Skip(BooksKept))
        {
            old.Delete();
        }
    }

    internal static BookText? Parse(BookHit book, string text)
    {
        Match start = Regex.Match(text, @"\*\*\* ?START OF TH(?:E|IS) PROJECT GUTENBERG EBOOK.*?\*\*\*", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!start.Success)
        {
            return null;
        }

        string head = text[..start.Index];
        if (!head.Contains("anyone anywhere", StringComparison.OrdinalIgnoreCase) ||
            head.Contains("COPYRIGHTED Project Gutenberg", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string body = text[(start.Index + start.Length)..];
        Match end = Regex.Match(body, @"\*\*\* ?END OF TH(?:E|IS) PROJECT GUTENBERG EBOOK", RegexOptions.IgnoreCase);
        if (end.Success)
        {
            body = body[..end.Index];
        }

        string Field(string name) =>
            Regex.Match(head, $@"^{name}:[ \t]*(.+?)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } line
                ? line.Groups[1].Value : string.Empty;
        // Underscores mark italics. A quote from the text would otherwise not be found again.
        body = Regex.Replace(body.Replace("\r\n", "\n"), @"_([^_\n]+(?:\n[^_\n]+)?)_", "$1").Trim();
        string edition = Field("Original publication");
        return new BookText(
            book, Field("Author"), Field("Translator"), (edition.Length > 0 ? edition + ", " : string.Empty) + "eBook " + book.Id, body);
    }

    private async Task<IReadOnlyList<GutenbergBook>> LoadCatalogAsync(CancellationToken cancellation)
    {
        string path = Path.Combine(folder, "pg_catalog.csv.gz");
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
                        throw new InvalidDataException("The catalogue of Project Gutenberg has another form than expected.");
                    }

                    Directory.CreateDirectory(folder);
                    await File.WriteAllBytesAsync(path + ".new", file, cancellation);
                    File.Move(path + ".new", path, overwrite: true);
                }
                catch (Exception ex) when (File.Exists(path) && !cancellation.IsCancellationRequested)
                {
                    // An old catalogue lacks only the newest books.
                    CrashLog.Write("GutenbergLibrary.LoadCatalogAsync", ex);
                }
            }

            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (_loaded is { } loaded && loaded.Path == path && loaded.Stamp == stamp)
            {
                return loaded.Books;
            }

            IReadOnlyList<GutenbergBook> books = await Task.Run(() => ParseCatalog(File.ReadAllBytes(path)), cancellation);
            _loaded = (path, stamp, books);
            return books;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    internal static IReadOnlyList<GutenbergBook> ParseCatalog(byte[] gzip)
    {
        using var reader = new StreamReader(new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress), Encoding.UTF8);
        var books = new List<GutenbergBook>();
        Dictionary<string, int>? columns = null;
        foreach (List<string> row in Rows(reader.ReadToEnd()))
        {
            if (columns is null)
            {
                columns = row.Select((name, place) => (name, place)).DistinctBy(c => c.name).ToDictionary(c => c.name, c => c.place);
                if (!new[] { "Text#", "Type", "Title", "Language", "Authors", "Subjects" }.All(columns.ContainsKey))
                {
                    return [];
                }

                continue;
            }

            string Cell(string name) => columns[name] < row.Count ? row[columns[name]] : string.Empty;
            if (Cell("Type") == "Text" && int.TryParse(Cell("Text#"), out int id))
            {
                books.Add(new GutenbergBook(
                    id, Regex.Replace(Cell("Title"), @"\s+", " ").Trim(), Cell("Language"), Cell("Authors"), Cell("Subjects")));
            }
        }

        return books;
    }

    /// <summary>A quoted cell can hold commas, line breaks, and doubled quotation marks.</summary>
    private static IEnumerable<List<string>> Rows(string csv)
    {
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < csv.Length; i++)
        {
            char c = csv[i];
            if (quoted)
            {
                if (c != '"')
                {
                    cell.Append(c);
                }
                else if (i + 1 < csv.Length && csv[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(cell.ToString());
                    cell.Clear();
                    break;
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    yield return row;
                    row = [];
                    break;
                case '\r':
                    break;
                default:
                    cell.Append(c);
                    break;
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            yield return row;
        }
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(PublicNetworkHandler.Create()) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = MaxDownload };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ScholarlySearch.UserAgent);
        return http;
    }

    private static async Task<byte[]> DownloadAsync(string address, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await Http.GetAsync(address, cancellation);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellation);
    }
}
