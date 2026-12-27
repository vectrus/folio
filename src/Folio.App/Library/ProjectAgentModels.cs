using System.Text.Json.Serialization;

namespace Folio.App.Library;

/// <summary>
/// Compact on-disk handoff for agents. Read <c>agent.json</c> first; open
/// the document of an item only when needed. Do not dump the whole project.
/// </summary>
public sealed class ProjectAgentManifest
{
    public int SchemaVersion { get; set; } = 1;

    public string ReadMeFirst { get; set; } =
        "Read agent.json only. Open an item by its file when needed. Prefer focusItemIds. Do not dump the project. Also read library guidance/FOLIO.md, RULES.md, and MORAL.md.";

    public string ProjectId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Goal { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Status { get; set; } = ProjectStatus.Active;

    /// <summary>Linked user workspace folder (Documents\…), if any.</summary>
    public string? WorkspaceRoot { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<string> NextActions { get; set; } = new() { "continue-research", "red-team" };
    public List<string> FocusItemIds { get; set; } = new();
    public List<ProjectAgentItem> Items { get; set; } = new();
    public List<ProvenanceEvent> RecentProvenance { get; set; } = new();
}

public sealed class ProjectAgentItem
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public LibraryItemKind Kind { get; set; } = LibraryItemKind.Other;
    public int Chars { get; set; }

    /// <summary>The document in the project folder.</summary>
    public string? File { get; set; }
    public string? Source { get; set; }
    public List<string> From { get; set; } = new();
    public string Blurb { get; set; } = string.Empty;
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Canonical project/item when this catalog row is an internal link.</summary>
    public string? LinkedProjectId { get; set; }
    public string? LinkedItemId { get; set; }
}

public sealed class ProvenanceEvent
{
    public DateTimeOffset Utc { get; set; } = DateTimeOffset.UtcNow;
    public string Op { get; set; } = string.Empty;
    public string? ItemId { get; set; }
    public string? Title { get; set; }
    public LibraryItemKind? Kind { get; set; }
    public string? SourceHint { get; set; }
    public List<string>? DerivedFrom { get; set; }
    public string? CreatedBy { get; set; }
    public int? Chars { get; set; }
    public string? Note { get; set; }
}

public static class ProjectStatus
{
    public const string Active = "active";
    public const string Paused = "paused";
    public const string Done = "done";
}

public static class LibraryCreatedBy
{
    public const string Ingest = "ingest";
    public const string User = "user";
    public const string Research = "research";
    public const string RedTeam = "red-team";
    public const string Summarize = "summarize";
    public const string Discuss = "discuss";
    public const string Blog = "blog";
    public const string Website = "website";
    public const string QuickNote = "quick-note";
    public const string Memory = "memory";
}
