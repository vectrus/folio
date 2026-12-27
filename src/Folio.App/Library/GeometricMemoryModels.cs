namespace Folio.App.Library;

public sealed class GeometricMemoryIndex
{
    public int SchemaVersion { get; set; } = 1;
    public int TextVersion { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public int NodeCount { get; set; }
    public Dictionary<string, double> Idf { get; set; } = new(StringComparer.Ordinal);
    public List<GeometricMemoryNode> Nodes { get; set; } = new();
    public Dictionary<string, string> ItemFingerprints { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<GeometricMemorySkippedItem> Skipped { get; set; } = new();
    public List<GeometricMemoryEdge> Edges { get; set; } = new();
    public List<GeometricMemoryPassage> Passages { get; set; } = new();
    public Dictionary<string, double> PassageIdf { get; set; } = new(StringComparer.Ordinal);
    public int LayoutVersion { get; set; }
    public string? LoadWarning { get; set; }
}

public sealed class GeometricMemorySkippedItem
{
    public string ProjectId { get; set; } = string.Empty;
    public string ItemId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
}

public sealed class GeometricMemoryNode
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string ItemId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public LibraryItemKind Kind { get; set; } = LibraryItemKind.Other;
    public string Blurb { get; set; } = string.Empty;
    public List<string> Concepts { get; set; } = new();
    public Dictionary<string, double> Tf { get; set; } = new(StringComparer.Ordinal);
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public string? ClusterId { get; set; }
    public string? ClusterLabel { get; set; }
    public List<GeometricNeighbor> Neighbors { get; set; } = new();
    public string? ContentHash { get; set; }
    public string? CreatedBy { get; set; }
    public List<string> DerivedFromItemIds { get; set; } = new();

    public string DisplayLabel =>
        $"{Title}  ·  {ProjectName}";
}

public enum GeometricEdgeKind
{
    Similar,
    DerivedFrom,
    Linked,
}

public sealed class GeometricMemoryEdge
{
    public string FromId { get; set; } = string.Empty;
    public string ToId { get; set; } = string.Empty;
    public GeometricEdgeKind Kind { get; set; } = GeometricEdgeKind.Similar;
    public double Score { get; set; }
    public List<string> SharedTerms { get; set; } = new();
}

public sealed class GeometricNeighbor
{
    public string NodeId { get; set; } = string.Empty;
    public double Similarity { get; set; }
}

public sealed class GeometricMemoryPassage
{
    public string Id { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public string Heading { get; set; } = string.Empty;
    public int Start { get; set; }
    public int Length { get; set; }

    /// <summary>Weighted number of terms before <see cref="Tf"/> was normalized to shares.</summary>
    public double TermTotal { get; set; }

    public Dictionary<string, double> Tf { get; set; } = new(StringComparer.Ordinal);
}

public sealed record GeometricMemoryHit(
    GeometricMemoryNode Node,
    double Similarity,
    string Excerpt,
    string Heading = "",
    IReadOnlyList<string>? SharedTerms = null,
    string Origin = "",
    string? RelatedTo = null,
    IReadOnlyList<GeometricMemoryNode>? AlsoStoredAs = null,
    IReadOnlyList<string>? TimeNotes = null,
    DerivedSourceStatus? Sources = null,
    ArticlePublication? Publication = null);

public sealed record GeometricMemoryQueryResult(
    IReadOnlyList<GeometricMemoryHit> Hits,
    string Markdown,
    string Summary);
