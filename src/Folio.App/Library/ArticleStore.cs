using System.Text.RegularExpressions;
using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>Everything an article starts from: one document, more sources, and links.</summary>
public sealed record ArticleInput(
    string Title,
    string Markdown,
    IReadOnlyList<SessionSource> Sources,
    IReadOnlyList<WebSearchHit> Links,
    IReadOnlyList<string> SourceItemIds)
{
    public static ArticleInput FromDocument(string title, string markdown, string? itemId = null) =>
        new(title, markdown, [], [], itemId is null ? [] : [itemId]);
}

/// <summary>
/// Drafts and published articles, each in a project of its own. An article keeps its id when it moves,
/// so open tabs, links, and later edits still find it.
/// </summary>
public sealed class ArticleStore(LibraryStore store)
{
    public const string DraftRole = "article-drafts";
    public const string PublishedRole = "published-articles";
    public const string DraftProjectName = "Article drafts";
    public const string PublishedProjectName = "Published articles";

    private static readonly Regex OpenQuestions = new(
        @"^#{1,6}\s*(vragen aan|questions for)\b.*$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    public LibraryStore Library => store;

    public static ArticleStore FromSettings(AppSettings? settings = null) => new(LibraryStore.FromSettings(settings));

    public LibraryProject EnsureDrafts() =>
        Ensure(DraftRole, DraftProjectName, "Articles you are working on.");

    public LibraryProject EnsurePublished() =>
        Ensure(PublishedRole, PublishedProjectName, "Articles that are out, with the place and date of publication.");

    private LibraryProject Ensure(string role, string name, string description) =>
        store.ListProjects().FirstOrDefault(p => string.Equals(p.Role, role, StringComparison.OrdinalIgnoreCase))
        ?? store.CreateProject(name, description, role: role);

    /// <summary>
    /// Saves an article as a draft, or saves over <paramref name="existing"/> when that article is still
    /// in the library. A published article stays published.
    /// </summary>
    public LibraryItemRef SaveDraft(
        string title,
        string markdown,
        IReadOnlyList<string>? sourceItemIds = null,
        LibraryItemRef? existing = null,
        string? sourceFile = null)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            throw new InvalidOperationException("This article is empty.");
        }

        existing = existing is null ? null : LibraryItemSaver.Resolve(store, existing);
        if (existing is null && sourceFile is not null)
        {
            existing = FindByFile(sourceFile);
        }

        if (existing is not null)
        {
            store.UpdateMarkdownItem(existing.ProjectId, existing.ItemId, title, markdown);
            return existing;
        }

        LibraryAddResult added = store.AddMarkdownItemDetailed(
            EnsureDrafts().Id,
            title,
            markdown,
            LibraryItemKind.Blog,
            sourceHint: sourceFile,
            derivedFromItemIds: sourceItemIds,
            createdBy: LibraryCreatedBy.Blog,
            keepOwnCopy: true);
        return new LibraryItemRef(added.ProjectId, added.Item.Id);
    }

    /// <summary>Records where the article went and moves it to the published articles.</summary>
    public LibraryItemRef MarkPublished(LibraryItemRef article, string place, string? url, DateTimeOffset date)
    {
        string? address = NormalizeUrl(url);
        string where = string.IsNullOrWhiteSpace(place)
            ? address is null ? string.Empty : new Uri(address).Host
            : place.Trim();
        if (where.Length == 0)
        {
            throw new InvalidOperationException("Fill in where the article was published, or its address.");
        }

        return Move(article, EnsurePublished(), new ArticlePublication(where, address, date));
    }

    public LibraryItemRef BackToDraft(LibraryItemRef article) => Move(article, EnsureDrafts(), null);

    private LibraryItemRef Move(LibraryItemRef article, LibraryProject target, ArticlePublication? publication)
    {
        LibraryItemRef current = LibraryItemSaver.Resolve(store, article)
            ?? throw new InvalidOperationException("This article is no longer in the library.");
        LibraryItem moved = store.MoveItem(current.ProjectId, current.ItemId, target.Id, item =>
        {
            item.Kind = LibraryItemKind.Blog;
            item.Publication = publication;
        });
        return new LibraryItemRef(target.Id, moved.Id);
    }

    /// <summary>Places used before, most recent first.</summary>
    public IReadOnlyList<string> ListPlaces() =>
        store.ListProjects()
            .SelectMany(p => p.Items)
            .Where(i => i.Publication is not null)
            .OrderByDescending(i => i.Publication!.Date)
            .Select(i => i.Publication!.Place)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private LibraryItemRef? FindByFile(string path) =>
        store.ListProjects()
            .Where(p => p.Role is DraftRole or PublishedRole)
            .SelectMany(p => p.Items.Where(i => LibraryContentIdentity.HintsMatch(i.SourceHint, path))
                .Select(i => new LibraryItemRef(p.Id, i.Id)))
            .FirstOrDefault();

    public static string TitleOf(string markdown, string fallback)
    {
        Match heading = Regex.Match(markdown, @"^#\s+(.+?)\s*#*\s*$", RegexOptions.Multiline);
        string title = heading.Success ? heading.Groups[1].Value.Replace("**", string.Empty).Trim() : string.Empty;
        return title.Length > 0 ? title : string.IsNullOrWhiteSpace(fallback) ? "Untitled article" : fallback.Trim();
    }

    /// <summary>A draft can end with questions to the author. Those do not belong in a published text.</summary>
    public static bool HasOpenQuestions(string markdown) => OpenQuestions.IsMatch(markdown);

    /// <summary>Null when empty. Throws when it is not a web address.</summary>
    public static string? NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        string text = url.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) &&
               uri.Scheme is "http" or "https" &&
               uri.Host.Contains('.')
            ? uri.AbsoluteUri
            : throw new InvalidOperationException("This is not a web address: " + url.Trim());
    }
}
