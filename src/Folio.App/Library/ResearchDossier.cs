using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>
/// One saved research session: original document, used files/URLs, notes, and further reading.
/// </summary>
public sealed class ResearchDossier
{
    public int SchemaVersion { get; set; } = 1;
    public string ProjectId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Mode { get; set; } = "Research";
    public string? OriginalItemId { get; set; }
    public string? NotesItemId { get; set; }

    /// <summary>
    /// The researched document for each notes item in this project. The other fields describe only the last save.
    /// </summary>
    public Dictionary<string, string>? OriginalByNotes { get; set; }

    /// <summary>The document that these notes were recorded with, or null when that is not known.</summary>
    public string? OriginalFor(string? notesItemId) =>
        string.IsNullOrWhiteSpace(notesItemId) ? null
        : OriginalByNotes?.GetValueOrDefault(notesItemId) ??
          (string.Equals(NotesItemId, notesItemId, StringComparison.OrdinalIgnoreCase) ? OriginalItemId : null);

    public List<string> SourceItemIds { get; set; } = new();
    public List<ResearchDossierLink> FurtherReading { get; set; } = new();
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayLabel =>
        $"{UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {Title}";
}

public sealed class ResearchDossierLink
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Snippet { get; set; } = string.Empty;

    public WebSearchHit ToHit() =>
        new(Title, Url, Snippet, "dossier");

    public static ResearchDossierLink FromHit(WebSearchHit hit) => new()
    {
        Title = hit.Title ?? string.Empty,
        Url = hit.Url ?? string.Empty,
        Snippet = hit.Snippet ?? string.Empty,
    };
}

public sealed record ResearchDossierLoad
{
    public required ResearchDossier Dossier { get; init; }
    public required string ProjectName { get; init; }
    public required string DocumentTitle { get; init; }
    public required string DocumentMarkdown { get; init; }
    public required string PriorNotes { get; init; }
    public required IReadOnlyList<SessionSource> Sources { get; init; }
    public required IReadOnlyList<WebSearchHit> FurtherReading { get; init; }

    /// <summary>True when the open tab holds other text than the library item with the same title.</summary>
    public bool DiffersFromLibrary { get; init; }
}
