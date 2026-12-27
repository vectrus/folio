namespace Folio.App.Library;

public enum SessionSourceKind
{
    File,
    Url,
    Library,
    Memory,
    Text,
    LocalCheck,
}

/// <summary>
/// A book, file, URL, memory item, or pasted text attached to a Research or Blog session.
/// The original tab stays unchanged; agents read these as extra sources.
/// </summary>
public sealed class SessionSource
{
    public SessionSource(
        string title,
        SessionSourceKind kind,
        string markdown,
        string? url = null,
        string? hint = null,
        string? libraryProjectId = null,
        string? libraryItemId = null,
        bool localOnly = false,
        ArticlePublication? publication = null)
    {
        Publication = publication;
        LocalOnly = localOnly;
        Id = Guid.NewGuid().ToString("N");
        Title = string.IsNullOrWhiteSpace(title) ? "Untitled source" : title.Trim();
        Kind = kind;
        Markdown = markdown ?? string.Empty;
        Url = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        Hint = string.IsNullOrWhiteSpace(hint) ? null : hint.Trim();
        LibraryProjectId = string.IsNullOrWhiteSpace(libraryProjectId) ? null : libraryProjectId.Trim();
        LibraryItemId = string.IsNullOrWhiteSpace(libraryItemId) ? null : libraryItemId.Trim();
    }

    public string Id { get; }
    public string Title { get; }
    public SessionSourceKind Kind { get; }
    public string Markdown { get; }
    public string? Url { get; }
    public string? Hint { get; }
    public string? LibraryProjectId { get; }
    public string? LibraryItemId { get; }

    /// <summary>Set for the author's own published post.</summary>
    public ArticlePublication? Publication { get; }

    /// <summary>From a project that only local models may read.</summary>
    public bool LocalOnly { get; }

    public string DisplayLabel
    {
        get
        {
            string kind = Publication is not null ? "your published post" : Kind switch
            {
                SessionSourceKind.File => "file",
                SessionSourceKind.Url => "URL",
                SessionSourceKind.Library => "library",
                SessionSourceKind.Memory => "memory",
                SessionSourceKind.Text => "text",
                SessionSourceKind.LocalCheck => "local check",
                _ => "source",
            };
            return $"{Title} ({kind})";
        }
    }

    public string DedupeKey
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(LibraryItemId))
            {
                return "item:" + LibraryProjectId + "/" + LibraryItemId;
            }

            if (!string.IsNullOrWhiteSpace(Url))
            {
                return "url:" + Url;
            }

            if (!string.IsNullOrWhiteSpace(Hint))
            {
                return "hint:" + Hint;
            }

            return "title:" + Title + ":" + Markdown.Length;
        }
    }
}
