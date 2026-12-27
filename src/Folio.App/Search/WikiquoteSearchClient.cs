using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Folio.App.Search;

/// <summary>
/// Quotes from the English and Dutch Wikiquote. Volunteers collect them, and some are wrong. So each hit says
/// that it is a lead, and names the source that Wikiquote gives: that source can be the proof.
/// </summary>
public sealed class WikiquoteSearchClient(HttpClient? httpClient = null) : IWebSearchProvider
{
    /// <summary>A search hit does not show the source of a quote, so Folio reads the best pages of each language.</summary>
    private const int PagesToRead = 2;
    private const string Lead = "A lead, not proof.";

    public string Name => "Wikiquote";

    public async Task<IReadOnlyList<WebSearchHit>> SearchAsync(string query, int maxResults, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        int count = Math.Clamp(maxResults, 1, 20);
        return await WikimediaApi.InTurnAsync(["en", "nl"], count, cancellationToken, async language =>
        {
            var hits = new List<WebSearchHit>();
            foreach (WebSearchHit hit in await WikimediaApi.SearchAsync(httpClient, Name, language, query.Trim(), count, cancellationToken))
            {
                string? quote = hits.Count < PagesToRead ? await ReadAsync(hit.Title, language, query, cancellationToken) : null;
                hits.Add(hit with { Snippet = quote ?? $"{Lead} From the page: {hit.Snippet} … Open the page to see which source Wikiquote gives." });
            }

            return hits;
        });
    }

    private async Task<string?> ReadAsync(string title, string language, string query, CancellationToken cancellation)
    {
        try
        {
            using JsonDocument answer = await WikimediaApi.GetAsync(
                httpClient, Name, language, cancellation,
                ("action", "parse"), ("page", title), ("prop", "text"), ("redirects", "1"), ("disablelimitreport", "1"), ("disableeditsection", "1"));
            return answer.RootElement.TryGetProperty("parse", out JsonElement page)
                ? BestQuote(ScholarlySearch.ReadString(page, "text") ?? string.Empty, query) : null;
        }
        catch (InvalidOperationException ex)
        {
            // The search result itself still helps.
            CrashLog.Write("WikiquoteSearchClient.ReadAsync", ex);
            return null;
        }
    }

    /// <summary>The quote on a page that shares the most words with the search, with its source and its section.</summary>
    internal static string? BestQuote(string html, string query)
    {
        var words = Words(query);
        var sections = new SortedDictionary<int, string>();
        (string Quote, string Source, string Section, int Score)? best = null;
        IDocument page = new HtmlParser().ParseDocument(html);
        foreach (IElement junk in page.QuerySelectorAll("style, script, .toc, table, figure, sup.reference, .mw-editsection").ToList())
        {
            junk.Remove();
        }

        foreach (IElement line in page.QuerySelectorAll("br"))
        {
            line.TextContent = " ";
        }

        foreach (IElement element in page.QuerySelectorAll("h2, h3, h4, li"))
        {
            if (element.LocalName != "li")
            {
                int level = element.LocalName[1] - '0';
                foreach (int deeper in sections.Keys.Where(k => k >= level).ToList())
                {
                    sections.Remove(deeper);
                }

                sections[level] = ScholarlySearch.StripMarkup(element.InnerHtml);
                continue;
            }

            // An item inside another item, or in an indented block, tells about the quote above it.
            if (element.ParentElement?.Closest("li, dl") is not null)
            {
                continue;
            }

            var own = (IElement)element.Clone();
            foreach (IElement inner in own.QuerySelectorAll("ul, ol, dl").ToList())
            {
                inner.Remove();
            }

            // Dutch pages put the source in a block after the list of one quote.
            IElement? after = element.NextElementSibling is null ? element.ParentElement?.NextElementSibling : null;
            var notes = element.QuerySelectorAll("li, dd").Concat(after?.LocalName == "dl" ? after.QuerySelectorAll("li") : [])
                .Select(n => Text(n)).Where(n => n.Length > 0).ToList();
            string source = notes.FirstOrDefault(n => Regex.IsMatch(n, @"^(Bron|Source)\s*:")) ?? notes.FirstOrDefault() ?? string.Empty;
            string quote = Text(own);
            string section = string.Join(", ", sections.Values.Where(s => s.Length > 1 && s is not ("Quotes" or "Citaten")));
            if (quote.Length < 15 || Regex.IsMatch(section, "^(External links|See also|References|Externe links?|Zie ook|Bronnen)"))
            {
                continue;
            }

            int score = Words($"{quote} {source} {section}").Count(words.Contains);
            if (best is null || score > best.Value.Score)
            {
                best = (quote, Regex.Replace(source, @"^(Bron|Source)\s*:\s*", string.Empty), section, score);
            }
        }

        return best is not { } found ? null
            : $"{Lead} “{ScholarlySearch.Truncate(Regex.Replace(found.Quote, "^[\"“„]([^\"“”„]*)[\"”]$", "$1"), 500)}” " +
              (found.Source.Length > 0 ? $"Source that Wikiquote gives: {ScholarlySearch.Truncate(found.Source, 250).TrimEnd('.')}." : "Wikiquote names no source next to this quote.") +
              (found.Section.Length > 0 ? $" Section on the page: {found.Section}." : string.Empty);
    }

    private static string Text(IElement element) => Regex.Replace(element.TextContent, @"\s+", " ").Trim();

    private static HashSet<string> Words(string text) =>
        Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
}
