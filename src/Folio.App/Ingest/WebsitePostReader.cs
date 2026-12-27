using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Folio.App.Ingest;

/// <summary>One post as it is on a website.</summary>
/// <param name="TranslationOf">The address of the main version, when this page is a translation of it.</param>
public sealed record WebsitePost(
    string Title, string Url, DateTimeOffset Date, string Language, string? TranslationOf, string Markdown);

/// <param name="Unread">Pages that may hold a post but that Folio could not read, with the reason.</param>
public sealed record WebsitePosts(IReadOnlyList<WebsitePost> Posts, IReadOnlyList<(string Url, string Reason)> Unread, int PagesRead);

/// <summary>
/// Finds the posts of a website through its sitemap and its feed. A page is a post when it states when it was
/// published; a home page, a list, or a contact page does not.
/// </summary>
public static class WebsitePostReader
{
    public const int MaxPages = 2_000;
    private const int MaxSitemaps = 50;
    private const int PagesAtOnce = 4;

    public static async Task<WebsitePosts> ReadAsync(
        string address, IWebPageFetcher? web = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        string text = address.Trim();
        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out Uri? site) ||
            site.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Enter the address of a website, such as example.com.");
        }

        using WebPageFetcher? owned = web is null ? new WebPageFetcher() : null;
        IWebPageFetcher fetcher = web ?? owned!;
        progress?.Report("Looking for the list of pages…");
        var unread = new List<(string, string)>();
        List<Uri> pages = await FindPagesAsync(site, fetcher, unread, cancellationToken);
        if (pages.Count == 0)
        {
            throw new InvalidOperationException(
                $"Folio found no sitemap and no feed on {site.Host}. Use File → Import from URL for each post, and then Library → Mark current article as published.");
        }

        if (pages.Count > MaxPages)
        {
            unread.Add((site.AbsoluteUri, $"The site lists {pages.Count:N0} pages. Folio read the first {MaxPages:N0}."));
            pages = pages.Take(MaxPages).ToList();
        }

        var posts = new WebsitePost?[pages.Count];
        int done = 0;
        await Parallel.ForEachAsync(
            Enumerable.Range(0, pages.Count),
            new ParallelOptions { MaxDegreeOfParallelism = PagesAtOnce, CancellationToken = cancellationToken },
            async (i, cancellation) =>
            {
                WebPageFetchResult page = await fetcher.FetchAsync(pages[i], cancellation);
                string? problem = page.Success && page.Body is not null ? null : page.ErrorMessage ?? "Folio could not read this page.";
                if (problem is null)
                {
                    posts[i] = ReadPost(page.Body!, pages[i], out problem);
                }

                lock (unread)
                {
                    if (problem is not null)
                    {
                        unread.Add((pages[i].AbsoluteUri, problem));
                    }

                    progress?.Report($"Reading page {++done} of {pages.Count}…");
                }
            });
        return new WebsitePosts(
            posts.OfType<WebsitePost>().DistinctBy(p => p.Url).OrderByDescending(p => p.Date).ThenBy(p => p.TranslationOf is not null).ToList(),
            unread,
            pages.Count);
    }

    private static async Task<List<Uri>> FindPagesAsync(
        Uri site, IWebPageFetcher web, List<(string, string)> unread, CancellationToken cancellation)
    {
        async Task<string?> ReadAsync(Uri uri) => await web.FetchAsync(uri, cancellation) is { Success: true, Body: { } body } ? body : null;

        var pages = new Dictionary<string, Uri>(StringComparer.Ordinal);
        void Add(string? url)
        {
            // A sitemap can name other sites. Those are not this author's posts.
            if (Uri.TryCreate(site, url?.Trim(), out Uri? uri) && uri.Scheme is "http" or "https" && SameHost(uri, site))
            {
                pages.TryAdd(uri.GetLeftPart(UriPartial.Query), uri);
            }
        }

        string robots = await ReadAsync(new Uri(site, "/robots.txt")) ?? string.Empty;
        var queue = new Queue<Uri>(Regex.Matches(robots, @"^\s*sitemap:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)
            .Select(m => Uri.TryCreate(site, m.Groups[1].Value, out Uri? uri) ? uri : null)
            .OfType<Uri>().Where(u => SameHost(u, site))
            .Append(new Uri(site, "/sitemap.xml")));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (queue.TryDequeue(out Uri? next) && seen.Count < MaxSitemaps)
        {
            if (!seen.Add(next.AbsoluteUri) || await ReadAsync(next) is not { } xml || ParseXml(xml) is not { } sitemap)
            {
                continue;
            }

            bool index = sitemap.Name.LocalName == "sitemapindex";
            foreach (XElement place in sitemap.Elements().SelectMany(e => e.Elements().Where(c => c.Name.LocalName == "loc")))
            {
                if (!index)
                {
                    Add(place.Value);
                }
                else if (Uri.TryCreate(site, place.Value.Trim(), out Uri? child) && SameHost(child, site))
                {
                    queue.Enqueue(child);
                }
            }
        }

        // The feed names the newest posts, also those that a sitemap does not list yet.
        foreach (string path in new[] { "/feed/", "/rss.xml", "/atom.xml", "/index.xml" })
        {
            if (await ReadAsync(new Uri(site, path)) is { } xml && ParseXml(xml) is { } feed &&
                feed.Descendants().Where(e => e.Name.LocalName is "item" or "entry").ToList() is { Count: > 0 } entries)
            {
                foreach (XElement link in entries.SelectMany(e => e.Elements().Where(c => c.Name.LocalName == "link")))
                {
                    if (link.Attribute("rel")?.Value is null or "alternate")
                    {
                        Add(link.Attribute("href")?.Value ?? link.Value);
                    }
                }

                break;
            }
        }

        if (queue.Count > 0)
        {
            unread.Add((site.AbsoluteUri, $"The site has more than {MaxSitemaps} sitemaps. Folio read the first {MaxSitemaps}."));
        }

        return pages.Values.ToList();
    }

    private static XElement? ParseXml(string xml)
    {
        try
        {
            return XDocument.Parse(xml.TrimStart('\uFEFF', ' ', '\r', '\n', '\t')).Root;
        }
        catch (XmlException)
        {
            // A site often answers with an ordinary page when the file is not there.
            return null;
        }
    }

    private static bool SameHost(Uri a, Uri b)
    {
        static string Name(Uri uri) => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return string.Equals(Name(a), Name(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null when the page is not a post. <paramref name="problem"/> is set when it is one without readable text.</summary>
    internal static WebsitePost? ReadPost(string html, Uri page, out string? problem)
    {
        problem = null;
        IDocument document = new HtmlParser().ParseDocument(html);
        string? Meta(string property) => document.QuerySelector($"meta[property='{property}'], meta[name='{property}']")?.GetAttribute("content");
        string? Link(string selector) => document.QuerySelector(selector)?.GetAttribute("href") is { } href && Uri.TryCreate(page, href, out Uri? uri) &&
                                         SameHost(uri, page) ? uri.AbsoluteUri : null;

        (string? headline, string? stated) = StructuredPost(document);
        if (!DateTimeOffset.TryParse(
                Meta("article:published_time") ?? stated, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date))
        {
            return null;
        }

        IElement? body = Body(document);
        string title = Plain(document.QuerySelectorAll("h1").FirstOrDefault(h => Plain(h.TextContent).Length > 0)?.TextContent);
        title = title.Length > 0 ? title : Plain(headline ?? Meta("og:title") ?? document.Title);
        string text = body is null ? string.Empty : HtmlToMarkdown.Convert(body, page);
        text = Regex.Replace(text, @"\A# .*\n*", string.Empty);
        if (title.Length == 0 || PdfTextExtractor.CountNonWhitespace(text) < UrlIngestService.MinimumUsableNonWhitespaceChars)
        {
            problem = "This page says it is a post, but Folio found no text in it.";
            return null;
        }

        // Many sites set the first lines apart, above the text.
        IElement? intro = document.QuerySelectorAll(".lede, .lead, .standfirst, .entry-summary")
            .FirstOrDefault(e => !body!.Contains(e) && e.Closest("aside, footer") is null);
        string opening = intro is null ? string.Empty : HtmlToMarkdown.Convert(intro, page);
        string url = Link("link[rel=canonical]") ?? page.AbsoluteUri;
        string? main = Link("link[rel=alternate][hreflang=x-default]") ?? Link("link[rel=alternate][hreflang]");
        return new WebsitePost(
            title,
            url,
            date,
            (document.DocumentElement.GetAttribute("lang") ?? string.Empty).Split('-', '_')[0].ToLowerInvariant(),
            main == url ? null : main,
            $"# {title}\n\n{(opening.Length > 0 && !text.Contains(opening, StringComparison.Ordinal) ? opening + "\n\n" : string.Empty)}{text}\n");
    }

    /// <summary>The element with the most paragraph text. A page can hold more articles, such as reactions and teasers.</summary>
    private static IElement? Body(IDocument document)
    {
        static int Length(IElement element) => element.QuerySelectorAll("p").Sum(p => p.TextContent.Length);
        foreach (string selector in new[] { "[itemprop=articleBody]", ".entry-content, .post-content", "article", "main", "body" })
        {
            if (document.QuerySelectorAll(selector).MaxBy(Length) is { } found && Length(found) > 0)
            {
                return found;
            }
        }

        return null;
    }

    private static (string? Headline, string? Date) StructuredPost(IDocument document)
    {
        foreach (IElement script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using JsonDocument json = JsonDocument.Parse(script.TextContent);
                if (FindPost(json.RootElement) is { } post)
                {
                    return (Text(post, "headline"), Text(post, "datePublished"));
                }
            }
            catch (JsonException)
            {
                // Structured data is an extra. Pages with broken data still have their other marks.
            }
        }

        return (null, null);
    }

    private static JsonElement? FindPost(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().Select(FindPost).FirstOrDefault(p => p is not null);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        bool post = element.TryGetProperty("@type", out JsonElement type) &&
                    (type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().ToList() : [type])
                    .Any(t => t.ValueKind == JsonValueKind.String && t.GetString() is "BlogPosting" or "Article" or "NewsArticle" or "TechArticle");
        return post && Text(element, "datePublished") is not null ? element
            : element.TryGetProperty("@graph", out JsonElement graph) ? FindPost(graph)
            : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Plain(string? text) => Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();
}
