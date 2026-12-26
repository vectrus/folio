namespace Folio.App.Library;

public sealed class GeometricMemoryIndex
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public int NodeCount { get; set; }
    public Dictionary<string, double> Idf { get; set; } = new(StringComparer.Ordinal);
    public List<GeometricMemoryNode> Nodes { get; set; } = new();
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
    public List<GeometricNeighbor> Neighbors { get; set; } = new();
    public string? ContentHash { get; set; }

    public string DisplayLabel =>
        $"{Title}  ·  {ProjectName}  ·  ({X:0.00}, {Y:0.00})";
}

public sealed class GeometricNeighbor
{
    public string NodeId { get; set; } = string.Empty;
    public double Similarity { get; set; }
}

public sealed record GeometricMemoryHit(
    GeometricMemoryNode Node,
    double Similarity,
    string Excerpt);

public sealed record GeometricMemoryQueryResult(
    IReadOnlyList<GeometricMemoryHit> Hits,
    string Markdown,
    string Summary);
