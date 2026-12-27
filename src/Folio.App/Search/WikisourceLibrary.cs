using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Folio.App.Search;

/// <summary>
/// Texts from Wikisource, in the language of the person and in English. A long work has one page for each chapter,
/// so Folio looks for the chapter that fits. Only the search words and the names of the wished books are sent.
/// </summary>
public sealed class WikisourceLibrary(HttpClient? http = null) : IBookSource
{
    private const int PerWork = 2;
    private readonly ConcurrentDictionary<string, WikisourcePage> _read = new();

    public string Name => "Wikisource";

    public string RightsNote =>
        "Wikisource takes only texts that are in the public domain or have a free licence, and mostly follows the law of the USA. " +
        "See the page for the licence, and check the law of your own country before you quote a long piece.";

    public string SearchStatus => "Looking in Wikisource…";

    /// <summary>Reads the best pages at once: only a page itself shows its author and whether somebody checked the text.</summary>
    public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
    {
        _read.Clear();
        var lists = new List<(int Order, string Language, IReadOnlyList<string> Pages)>();
        Exception? problem = null;
        foreach (string language in new[] { search.Language, "en" }.Where(l => Regex.IsMatch(l, "^[a-z]{2,3}$")).Distinct())
        {
            try
            {
                await FindPagesAsync(search, language, (order, pages) => lists.Add((order, language, pages)), cancellation);
            }
            catch (InvalidOperationException ex)
            {
                CrashLog.Write("WikisourceLibrary.SearchAsync " + language, ex);
                problem = ex;
            }
        }

        // First the best page of every search, then the second one.
        IEnumerable<(string Language, string Page)> pages = lists.OrderBy(l => l.Order)
            .SelectMany(l => l.Pages.Select((page, place) => (l.Language, Page: page, place)))
            .OrderBy(p => p.place).Select(p => (p.Language, p.Page)).Distinct()
            .GroupBy(p => (p.Language, Work(p.Page))).SelectMany(g => g.Take(PerWork).Select((p, place) => (p, place)))
            .OrderBy(p => p.place).Select(p => p.p).Take(count * 2);
        var good = new List<BookHit>();
        var notProofread = new List<BookHit>();
        foreach (var (language, title) in pages)
        {
            try
            {
                if (await FetchAsync(language, title, cancellation) is { } page && _read.TryAdd(page.Text.Book.Id, page))
                {
                    (page.Quality is 1 or 2 ? notProofread : good).Add(page.Text.Book);
                }
            }
            catch (InvalidOperationException ex)
            {
                CrashLog.Write("WikisourceLibrary.SearchAsync " + title, ex);
                problem = ex;
            }

            if (good.Count == count)
            {
                break;
            }
        }

        List<BookHit> found = good.Concat(notProofread).Take(count).ToList();
        return found.Count == 0 && problem is not null ? throw new InvalidOperationException(problem.Message, problem) : found;
    }

    public async Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation)
    {
        if (_read.TryGetValue(book.Id, out WikisourcePage? page))
        {
            return page.Text;
        }

        string[] id = book.Id.Split(':', 2);
        return id.Length == 2 ? (await FetchAsync(id[0], id[1], cancellation))?.Text : null;
    }

    private async Task FindPagesAsync(BookSearch search, string language, Action<int, IReadOnlyList<string>> found, CancellationToken cancellation)
    {
        async Task<IReadOnlyList<string>> Search(string words, int count) => words.Trim().Length == 0 ? [] :
            (await WikimediaApi.SearchAsync(http, Name, language, words, count, cancellation)).Select(h => h.Title).ToList();

        int order = 0;
        foreach (BookWish wish in search.Wishes.Where(w => w.Title.Trim().Length > 0).Take(3))
        {
            string title = Plain(Regex.Replace(wish.Title.Trim(), @"(?<=\w)\s*[:;(\[].*$", string.Empty));
            string brief = string.Join(' ', Plain(wish.Title.Trim().Split(',')[0]).Split(' ').Take(3));
            string? work = null;
            // The search engine wants every word, and old titles have old spellings. So a shorter title is the second try.
            foreach (string words in new[] { title, brief }.Distinct().TakeWhile(_ => work is null))
            {
                IEnumerable<string> works = (await Search($"{Plain(wish.Author)} {words}", 20)).Select(Work).Distinct();
                // The search already asked for the author, and a title seldom names one.
                work = BookSources.Rank(
                    works, w => (w, wish.Author, string.Empty, language), new BookSearch([wish with { Title = title }], [], language), 1).FirstOrDefault();
            }

            if (work is null)
            {
                order++;
                continue;
            }

            HashSet<string> known = [.. Words(wish.Author), .. Words(work)];
            string asked = string.Join(" OR ", search.Queries.SelectMany(Words).Where(w => !known.Contains(w)).Distinct().Take(12));
            IReadOnlyList<string> chapters = asked.Length == 0 ? [] : await Search($"{asked} prefix:{work}/", PerWork);
            found(order++, chapters.Count > 0 ? chapters : [work]);
        }

        foreach (string query in search.Queries.Take(3))
        {
            found(order++, await Search(Plain(query), 6));
        }
    }

    private async Task<WikisourcePage?> FetchAsync(string language, string title, CancellationToken cancellation)
    {
        using JsonDocument answer = await WikimediaApi.GetAsync(
            http, Name, language, cancellation,
            ("action", "parse"), ("page", title), ("prop", "text|categories"), ("redirects", "1"), ("disablelimitreport", "1"), ("disableeditsection", "1"));
        if (!answer.RootElement.TryGetProperty("parse", out JsonElement page))
        {
            return null;
        }

        string[] categories = page.TryGetProperty("categories", out JsonElement list)
            ? list.EnumerateArray().Select(c => ScholarlySearch.ReadString(c, "category") ?? string.Empty).ToArray() : [];
        string name = ScholarlySearch.ReadString(page, "title") ?? title;
        string html = ScholarlySearch.ReadString(page, "text") ?? string.Empty;
        return await Task.Run(() => Parse(language, name, html, categories), cancellation);
    }

    /// <summary>Null for a page that only points to other pages.</summary>
    internal static WikisourcePage? Parse(string language, string title, string html, IReadOnlyList<string> categories)
    {
        if (categories.Any(c => Regex.IsMatch(c, "(disambiguation|versions|translations)[ _]pages$|doorverwijs", RegexOptions.IgnoreCase)))
        {
            return null;
        }

        IDocument page = new HtmlParser().ParseDocument(html);
        string Field(params string[] places) => places.Select(p => page.QuerySelector(p)?.TextContent ?? string.Empty)
            .Select(t => Regex.Replace(t, @"\s+", " ").Trim()).FirstOrDefault(t => t.Length > 0) ?? string.Empty;

        // The English header template, the new Dutch one, and the old Dutch one: a table with "door …" and "vertaald door …".
        List<string> old = page.QuerySelectorAll(".ws-noexport table i").Select(e => Regex.Replace(e.TextContent, @"\s+", " ").Trim()).ToList();
        string Old(string start) => old.FirstOrDefault(t => t.StartsWith(start, StringComparison.Ordinal))?[start.Length..] ?? string.Empty;
        string author = ScholarlySearch.FirstNonEmpty(Field("#ws-author", ".ws-koptekst-auteur"), Old("door "));
        string translator = Regex.Replace(
            ScholarlySearch.FirstNonEmpty(Field("#ws-translator", ".ws-koptekst-vertaler"), Old("vertaald door ")),
            @"^\(?(vertaald door|vertaling|vertaler)\s*:?\s*|\)$", string.Empty, RegexOptions.IgnoreCase);
        string year = Field("#ws-year");
        if (year.Length == 0)
        {
            year = string.Join(", ", new[] { Field("th.ws-koptekst-info-druk"), Field("td.ws-koptekst-info-druk") }.Where(p => p.Length > 0)).TrimEnd('.');
        }

        // 1 is not proofread, 2 is a problem, 3 is proofread, and 4 is checked by a second person. An empty page has 0.
        List<int> qualities = page.QuerySelectorAll("[data-page-quality]").Select(e => e.GetAttribute("data-page-quality") ?? string.Empty)
            .Concat(page.QuerySelectorAll("a[class*='prp-pagequality-']").Select(e => Regex.Match(e.ClassName ?? string.Empty, @"prp-pagequality-(\d)").Groups[1].Value))
            .Select(q => int.TryParse(q, out int quality) ? quality : 0).Where(q => q > 0).ToList();
        int? worst = qualities.Count == 0 ? null : qualities.Any(q => q < 3) ? qualities.Where(q => q < 3).Max() : qualities.Min();

        foreach (IElement junk in page.QuerySelectorAll(
            "style, script, .ws-noexport, .noprint, .ws-header, #ws-data, .ws-koptekst, .ws-onder-koptekst, .pagenum, .paginanummer, " +
            ".toc, .mw-editsection, .licenseContainer, .navbox, sup.reference, .mw-cite-backlink, " +
            // Hidden settings of a page, and boxes for volunteers.
            "[style*='display:none'], table[class*='mbox']").ToList())
        {
            junk.Remove();
        }

        var text = new StringBuilder();
        Write(page.Body!, text);
        string body = Regex.Replace(Regex.Replace(text.ToString(), @" *\n *", "\n"), @"\n{3,}", "\n\n").Trim();
        List<IElement> links = page.QuerySelectorAll("a").ToList();
        int linked = links.Sum(a => a.TextContent.Length);
        int chapters = links.Count(a => a.GetAttribute("title")?.StartsWith(title + "/", StringComparison.Ordinal) == true);
        if (body.Length < 40 || (links.Count >= 3 && linked * 2 > body.Length) || (chapters >= 2 && body.Length - linked < 2000))
        {
            return null;
        }

        string edition = string.Join(", ", new[]
        {
            year,
            worst switch { null => string.Empty, 4 => "text checked by two people", 3 => "text proofread", _ => "text not proofread yet" },
        }.Where(p => p.Length > 0));
        var book = new BookHit(
            $"{language}:{title}", title.Replace("/", ", ", StringComparison.Ordinal), author.Length > 0 ? author : "author not named", language,
            WikimediaApi.PageAddress("Wikisource", language, title));
        return new WikisourcePage(new BookText(book, author, translator, edition, body), worst);
    }

    private static void Write(INode node, StringBuilder text)
    {
        foreach (INode child in node.ChildNodes)
        {
            if (child is IText words)
            {
                text.Append(Regex.Replace(words.Data.Replace("\u00AD", string.Empty).Replace("\u200B", string.Empty), @"\s+", " "));
            }
            else if (child is IElement element)
            {
                string around = element.LocalName switch
                {
                    "p" or "div" or "blockquote" or "table" or "ul" or "ol" or "dl" or "hr" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => "\n\n",
                    "li" or "tr" or "dd" or "dt" => "\n",
                    "td" or "th" => " ",
                    _ => string.Empty,
                };
                text.Append(element.LocalName == "br" ? "\n" : around);
                Write(element, text);
                text.Append(around);
            }
        }
    }

    private static string Work(string page) => page.Split('/')[0];

    /// <summary>Signs and capital words such as OR would steer the search engine.</summary>
    private static string Plain(string text) => Regex.Replace(text, @"[^\p{L}\p{M}\p{N}]+", " ").Trim().ToLowerInvariant();

    private static IEnumerable<string> Words(string text) => Plain(text).Split(' ').Where(w => w.Length > 3);
}

/// <param name="Quality">The lowest state of proofreading of its pages. Null when no scan lies behind the text.</param>
internal sealed record WikisourcePage(BookText Text, int? Quality);
