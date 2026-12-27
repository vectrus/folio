using System.Text.Json.Serialization;

namespace Folio.App.Library;

public enum LibraryItemKind
{
    Source,
    Research,
    RedTeam,
    Summarize,
    Discuss,
    Blog,
    Note,
    Other,
}

public enum ProjectSharing
{
    /// <summary>Memory may use these items in any session.</summary>
    Shared,

    /// <summary>Only sessions that attach this project read it.</summary>
    ThisProjectOnly,

    /// <summary>As <see cref="ThisProjectOnly"/>, and only models on this computer may read it.</summary>
    LocalModelsOnly,
}

public sealed class LibraryIndex
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>1 after existing duplicate copies have been collapsed into links.</summary>
    public int DedupVersion { get; set; }

    public List<string> ProjectIds { get; set; } = new();
}

public sealed class LibraryProject
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>Short research goal for agents (keep under ~240 chars).</summary>
    public string Goal { get; set; } = string.Empty;

    /// <summary>Current state blurb for agents (keep under ~400 chars).</summary>
    public string Summary { get; set; } = string.Empty;

    public string Status { get; set; } = ProjectStatus.Active;

    /// <summary>
    /// Optional role marker. <c>article-ideas</c> is the inbox for quick notes.
    /// </summary>
    public string? Role { get; set; }

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Whether sessions about something else, or internet models, may read this project.</summary>
    public ProjectSharing Sharing { get; set; } = ProjectSharing.Shared;

    /// <summary>Preferred item ids when continuing work (token-efficient focus).</summary>
    public List<string> FocusItemIds { get; set; } = new();

    /// <summary>
    /// The folder of this project, inside the library. The documents live here under their own names,
    /// and the project has the name of the folder.
    /// </summary>
    public string? WorkspaceRootPath { get; set; }

    public List<LibraryItem> Items { get; set; } = new();

    /// <summary>Items whose document is gone from the folder. They come back when it turns up again.</summary>
    public List<LibraryItem> MissingItems { get; set; } = new();

    /// <summary>When the folder itself was found to be gone. The library does not list the project then.</summary>
    public DateTimeOffset? FolderMissingUtc { get; set; }

    /// <summary>The folder inside the library, such as "projects\Tesla". Filled in when the project is loaded.</summary>
    [JsonIgnore]
    public string Location { get; set; } = string.Empty;

    /// <summary>Name for a list of projects. Folders in other folders show where they are.</summary>
    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrEmpty(Location) ? Name : Location;
}

public sealed class LibraryItem
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public LibraryItemKind Kind { get; set; } = LibraryItemKind.Other;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When Folio last saved a different text for this item. Empty when it never did, or before this was kept.</summary>
    public DateTimeOffset? ChangedUtc { get; set; }

    /// <summary>The item that the user marked as the newer version of this one.</summary>
    public string? ReplacedByItemId { get; set; }

    public string? SourceHint { get; set; }

    /// <summary>Name of the document in the project folder.</summary>
    public string? FileName { get; set; }

    /// <summary>Last write time and size of the document when Folio last read it.</summary>
    public long? FileTicks { get; set; }

    public long? FileLength { get; set; }

    /// <summary>SHA-256 of a PDF or Word document, to see whether the text that was read still belongs to it.</summary>
    public string? FileHash { get; set; }

    /// <summary>When the document was found to be gone from the folder.</summary>
    public DateTimeOffset? MissingUtc { get; set; }

    /// <summary>A file in the folder that Folio has not read. Only the library window makes such rows.</summary>
    [JsonIgnore]
    public bool IsUnread { get; set; }

    /// <summary>The name as it is in the folder.</summary>
    [JsonIgnore]
    public string FileLabel => FileName ?? Title;

    /// <summary>Parent library item ids this was derived from.</summary>
    public List<string> DerivedFromItemIds { get; set; } = new();

    /// <summary>Content hash of each source at the moment this item was saved. Empty for items from before this was kept.</summary>
    public Dictionary<string, string>? SourceHashes { get; set; }

    /// <summary>Filled in by the window that shows the item, never stored.</summary>
    [JsonIgnore]
    public DerivedSourceStatus? SourceStatus { get; set; }

    [JsonIgnore]
    public bool HasSourceLabel => SourceStatus?.Label is not null;

    /// <summary>Who/what created this item (ingest, research, red-team, user, …).</summary>
    public string? CreatedBy { get; set; }

    /// <summary>Short one-line summary for agent indexes (≤160 chars).</summary>
    public string? Blurb { get; set; }

    public int CharCount { get; set; }

    /// <summary>
    /// <c>human</c> for a reading copy, <c>ai</c> for a research pack. Empty means the original file.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>The matching human or AI companion item, if Folio made one.</summary>
    public string? PairItemId { get; set; }

    /// <summary>SHA-256 of the normalized Markdown body.</summary>
    public string? ContentHash { get; set; }

    /// <summary>When set, this item is an internal link. The body lives on the canonical item.</summary>
    public string? LinkedProjectId { get; set; }

    /// <summary>Canonical item id this link points at.</summary>
    public string? LinkedItemId { get; set; }

    /// <summary>When true, the item stays in its project but memory ignores it.</summary>
    public bool HiddenFromMemory { get; set; }

    /// <summary>Where and when this article was published. Empty for drafts and other items.</summary>
    public ArticlePublication? Publication { get; set; }

    /// <summary>"draft" or the place of publication, for articles only.</summary>
    [JsonIgnore]
    public string ArticleLabel =>
        Publication is not null ? "published · " + Publication.Place
        : Kind == LibraryItemKind.Blog ? "draft"
        : string.Empty;

    [JsonIgnore]
    public bool IsArticle => ArticleLabel.Length > 0;

    [JsonIgnore]
    public bool IsLink =>
        !string.IsNullOrWhiteSpace(LinkedProjectId) &&
        !string.IsNullOrWhiteSpace(LinkedItemId);

    /// <summary>Generated human reading copy or AI research pack of another item.</summary>
    [JsonIgnore]
    public bool IsCompanionCopy =>
        string.Equals(Audience, LibraryAudience.Human, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Audience, LibraryAudience.Ai, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string DisplayLabel
    {
        get
        {
            string suffix = IsLink ? ", linked" : string.Empty;
            if (HiddenFromMemory)
            {
                suffix += ", hidden from memory";
            }
            if (string.Equals(Audience, LibraryAudience.Human, StringComparison.OrdinalIgnoreCase))
            {
                return $"{Title} ({Kind}, human{suffix})";
            }

            if (string.Equals(Audience, LibraryAudience.Ai, StringComparison.OrdinalIgnoreCase))
            {
                return $"{Title} ({Kind}, AI{suffix})";
            }

            return $"{Title} ({Kind}{suffix})";
        }
    }
}

/// <summary>Folio records a publication; it never posts an article itself.</summary>
public sealed record ArticlePublication(string Place, string? Url, DateTimeOffset Date)
{
    /// <summary>Two letters, such as "nl". Empty when Folio does not know it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; init; }

    /// <summary>The address of the main version, when this post is a translation of it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TranslationOf { get; init; }
}

public sealed class TrashRecord
{
    public string ProjectId { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public LibraryItem Item { get; set; } = new();
    public string? TrashDirectory { get; set; }

    /// <summary>A text that an update replaced. The item itself is still in its project.</summary>
    public bool IsEarlierVersion { get; set; }

    /// <summary>A whole deleted project.</summary>
    public bool IsProject { get; set; }

    /// <summary>Where the folder of a deleted project was, inside the library.</summary>
    public string? Folder { get; set; }

    [JsonIgnore]
    public string DisplayLabel =>
        IsProject ? Item.Title
        : IsEarlierVersion ? $"{Item.Title}, earlier version  ·  {ProjectName}"
        : $"{Item.Title}  ·  {ProjectName}";
}

public sealed record LibraryAddResult(
    LibraryItem Item,
    string ProjectId,
    bool Reused,
    bool Linked,
    bool Updated = false);

public static class LibraryAudience
{
    public const string Human = "human";
    public const string Ai = "ai";
}
