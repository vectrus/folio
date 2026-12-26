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

public sealed class LibraryIndex
{
    public int SchemaVersion { get; set; } = 1;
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

    /// <summary>Preferred item ids when continuing work (token-efficient focus).</summary>
    public List<string> FocusItemIds { get; set; } = new();

    /// <summary>
    /// Optional linked working folder (e.g. Documents\MyTopic). User files and a
    /// copy of agent.json live here; the library catalog stays under Library root.
    /// </summary>
    public string? WorkspaceRootPath { get; set; }

    public List<LibraryItem> Items { get; set; } = new();

    [JsonIgnore]
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(WorkspaceRootPath)
            ? Name
            : $"{Name}  ·  {WorkspaceRootPath}";
}

public sealed class LibraryItem
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public LibraryItemKind Kind { get; set; } = LibraryItemKind.Other;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? SourceHint { get; set; }

    /// <summary>Parent library item ids this was derived from.</summary>
    public List<string> DerivedFromItemIds { get; set; } = new();

    /// <summary>Who/what created this item (ingest, research, red-team, user, …).</summary>
    public string? CreatedBy { get; set; }

    /// <summary>Short one-line summary for agent indexes (≤160 chars).</summary>
    public string? Blurb { get; set; }

    public int CharCount { get; set; }

    [JsonIgnore]
    public string DisplayLabel => $"{Title} ({Kind})";
}
