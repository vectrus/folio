using System.Text.RegularExpressions;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App.Ai;

/// <summary>A text that may solve a remark. The model reads <paramref name="Text"/>; the source holds the whole document.</summary>
public sealed record BlogSupport(string Id, string Title, string Text, string Where, SessionSource? Source, string Rights = "")
{
    public string? Url => Source?.Url;
}

/// <summary>One way to solve a remark. The change reaches the article only when the person accepts it.</summary>
public sealed record BlogSolution(BlogChange Change, BlogSupport? Support, string Quote, string Warning);

public sealed record BlogHelp(string Answer, IReadOnlyList<BlogSolution> Solutions);

/// <summary>Looks for material about one remark: first in the library, then on the web. It asks no model.</summary>
public sealed class BlogSupportFinder(
    RoundContextBuilder.WebSearchRunner search,
    Func<string, CancellationToken, Task<string?>> readPage,
    IReadOnlyList<IBookSource>? books = null)
{
    private const int BookTextLength = 6_000;
    private const int AllBooksLength = 24_000;
    private const string OwnPost = "your own published post";
    private const int TextLength = 2_500;
    private const int PagesToRead = 4;
    private const int ShortestPage = 400;

    public static BlogSupportFinder Create(AppSettings settings) => new(
        (provider, queries, cancellation) => new WebSearchService(settings).SearchAsync(provider, queries, maxResultsPerQuery: 5, cancellation),
        async (url, cancellation) =>
        {
            DocumentIngestResult page = await UrlIngestService.IngestAsync(url, cancellationToken: cancellation);
            return page.Success ? page.Markdown : null;
        },
        BookSources.Create());

    /// <summary>Passages from the library. Texts that a model wrote stay out: they are what the remark is about.</summary>
    public static IReadOnlyList<BlogSupport> FromLibrary(LibraryStore store, string subject, IReadOnlyCollection<string> skipItemIds)
    {
        var modelOnly = store.ListProjects().SelectMany(p => p.Items)
            .Where(i => i.CreatedBy is LibraryCreatedBy.Research or LibraryCreatedBy.RedTeam or LibraryCreatedBy.Summarize or LibraryCreatedBy.Discuss &&
                        i.Kind != LibraryItemKind.Source && i.Publication is null)
            .Select(i => i.Id);
        GeometricMemoryQueryResult found = GeometricMemoryStore.ForLibrary(store).Query(
            store,
            subject,
            40_000,
            topK: 6,
            excludeNodeIds: new MemoryReach(0, 0, [.. skipItemIds, .. modelOnly]).NodesToSkip(store),
            excludeProjectIds: store.ListPrivateProjectIds(),
            mentionText: subject,
            excerptChars: 1_500,
            mentionedExcerptChars: 8_000);
        var texts = new List<BlogSupport>();
        foreach (GeometricMemoryHit hit in found.Hits)
        {
            LibraryItem? item = store.GetProject(hit.Node.ProjectId)?.Items.FirstOrDefault(i => i.Id == hit.Node.ItemId);
            if (item is null)
            {
                continue;
            }

            string whole;
            try
            {
                whole = store.ReadItemMarkdown(hit.Node.ProjectId, hit.Node.ItemId);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                continue;
            }

            if (item.Publication is null && (ResearchSourceFinder.IsResearchNotes(whole) || whole.TrimStart().StartsWith("# Blog draft:", StringComparison.Ordinal)))
            {
                continue;
            }

            texts.Add(new BlogSupport(
                $"L{texts.Count + 1}",
                hit.Node.Title,
                Relevant(whole, subject),
                item.Publication is null ? "your library, " + hit.Node.ProjectName : OwnPost,
                LibraryMentionFinder.ToSource(hit.Node.ProjectId, item, whole)));
        }

        return texts;
    }

    /// <summary>Search results, with the text of the first pages that Folio can read.</summary>
    public async Task<IReadOnlyList<BlogSupport>> FromWebAsync(
        WebSearchProviderKind provider, IReadOnlyList<string> queries, string subject, CancellationToken cancellation)
    {
        WebSearchResult result = await search(provider, queries, cancellation);
        List<WebSearchHit> hits = result.Hits.Take(8).ToList();
        if (hits.Count == 0 && result.Warnings.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", result.Warnings));
        }

        string?[] pages = await Task.WhenAll(hits.Select((hit, i) => i < PagesToRead ? ReadAsync(hit.Url, cancellation) : Task.FromResult<string?>(null)));
        return hits.Select((hit, i) =>
        {
            // A page with a few lines is mostly a login, a cookie question, or a block.
            bool read = pages[i]?.Trim().Length >= ShortestPage;
            return new BlogSupport(
                $"W{i + 1}",
                string.IsNullOrWhiteSpace(hit.Title) ? hit.Url : hit.Title,
                read ? Relevant(pages[i]!, subject + " " + string.Join(' ', queries)) : hit.Snippet,
                read ? "web page" : "search result only; Folio did not read the page",
                new SessionSource(string.IsNullOrWhiteSpace(hit.Title) ? hit.Url : hit.Title, SessionSourceKind.Url,
                    read ? pages[i]! : hit.Snippet, url: hit.Url, hint: hit.Url));
        }).Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
    }

    /// <summary>Passages from books that Folio downloads and reads, with what each place gave.</summary>
    public async Task<(IReadOnlyList<BlogSupport> Supports, IReadOnlyList<BookSourceResult> Places)> FromBooksAsync(
        BookSearch search, Action<string> onStatus, CancellationToken cancellation)
    {
        IReadOnlyList<BookSourceResult> places = await BookSources.FindAsync(
            books ?? [], search, (body, words) => Relevant(body, words, BookTextLength), onStatus, cancellation);
        List<BookPassages> found = places.SelectMany(p => p.Books).ToList();
        int room = Math.Min(BookTextLength, AllBooksLength / Math.Max(1, found.Count));
        List<BlogSupport> supports = found.Select((book, i) => new BlogSupport(
            $"G{i + 1}",
            book.Title,
            Relevant(book.Passages, search.Words, room),
            "book, " + book.Edition,
            new SessionSource(book.Title, SessionSourceKind.Url, book.Markdown, url: book.Text.Book.Url, hint: book.Edition),
            book.Source.RightsNote)).ToList();
        return (supports, places);
    }

    /// <summary>A search can find the author's own post. It must not look like somebody else's proof.</summary>
    public static IReadOnlyList<BlogSupport> MarkOwnPosts(LibraryStore store, IReadOnlyList<BlogSupport> pages) =>
        pages.Select(page => PublishedPosts.AtAddress(store, page.Url) is { } publication
            ? page with
            {
                Where = OwnPost,
                Source = new SessionSource(page.Title, SessionSourceKind.Url, page.Source!.Markdown, page.Url, page.Url, publication: publication),
            }
            : page).ToList();

    private async Task<string?> ReadAsync(string url, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            return await readPage(url, limit.Token);
        }
        catch (Exception) when (!cancellation.IsCancellationRequested)
        {
            // A page that cannot be read still counts as a search result.
            return null;
        }
    }

    /// <summary>The paragraphs that share the most words with the subject, in their own order.</summary>
    internal static string Relevant(string text, string subject, int room = TextLength)
    {
        if (text.Length <= room)
        {
            return text.Trim();
        }

        HashSet<string> words = Words(subject);
        var parts = Regex.Split(text.Replace("\r\n", "\n"), @"\n\s*\n")
            .Select((part, place) => (Text: part.Length > room ? part[..room] : part, place))
            .Where(p => !string.IsNullOrWhiteSpace(p.Text))
            .OrderByDescending(p => Words(p.Text).Count(words.Contains))
            .ThenBy(p => p.place);
        var chosen = new List<(string Text, int Place)>();
        int length = 0;
        foreach (var part in parts)
        {
            if (length + part.Text.Length > room && chosen.Count > 0)
            {
                break;
            }

            chosen.Add((part.Text.Trim(), part.place));
            length += part.Text.Length;
        }

        return string.Join("\n\n", chosen.OrderBy(p => p.Place).Select(p => p.Text));
    }

    private static HashSet<string> Words(string text) =>
        Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]{4,}").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
}
