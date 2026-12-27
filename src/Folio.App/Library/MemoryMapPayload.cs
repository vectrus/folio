using System.Text.Json;
using System.Text.Json.Serialization;

namespace Folio.App.Library;

/// <summary>
/// JSON contract between the Memory window and the offline 3D map page.
/// Titles stay plain text; the page writes them with textContent.
/// </summary>
public static class MemoryMapPayload
{
    public const string VirtualHost = "folio-memory.local";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string BuildGraphJson(
        GeometricMemoryIndex index,
        IReadOnlyCollection<string>? highlightIds = null,
        string? selectedNodeId = null,
        string? selectedEdgeKey = null)
    {
        var dto = new GraphDto
        {
            Nodes = index.Nodes.Select(n => new NodeDto
            {
                Id = n.Id,
                Title = n.Title ?? string.Empty,
                ProjectId = n.ProjectId,
                ProjectName = n.ProjectName ?? string.Empty,
                Kind = n.Kind.ToString(),
                ClusterId = n.ClusterId,
                ClusterLabel = n.ClusterLabel,
                X = Finite(n.X),
                Y = Finite(n.Y),
                Z = Finite(n.Z),
            }).ToList(),
            Edges = index.Edges.Select(e => new EdgeDto
            {
                Key = EdgeKey(e),
                FromId = e.FromId,
                ToId = e.ToId,
                Kind = e.Kind.ToString(),
                Score = Finite(e.Score),
                SharedTerms = e.SharedTerms ?? new List<string>(),
            }).ToList(),
            HighlightIds = highlightIds?.ToList() ?? new List<string>(),
            SelectedNodeId = selectedNodeId,
            SelectedEdgeKey = selectedEdgeKey,
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static bool TryReadEvent(string? json, GeometricMemoryIndex index, out MemoryMapEvent parsed)
    {
        parsed = new MemoryMapEvent();
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        MemoryMapEvent? incoming;
        try
        {
            incoming = JsonSerializer.Deserialize<MemoryMapEvent>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        if (incoming is null || string.IsNullOrWhiteSpace(incoming.Type))
        {
            return false;
        }

        var nodeIds = new HashSet<string>(index.Nodes.Select(n => n.Id), StringComparer.OrdinalIgnoreCase);
        var edgeKeys = new HashSet<string>(index.Edges.Select(EdgeKey), StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(incoming.NodeId) && !nodeIds.Contains(incoming.NodeId))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(incoming.EdgeKey) && !edgeKeys.Contains(incoming.EdgeKey))
        {
            return false;
        }

        parsed = incoming;
        return true;
    }

    public static string EdgeKey(GeometricMemoryEdge edge) =>
        $"{edge.Kind}|{edge.FromId}|{edge.ToId}";

    public static bool IsAllowedNavigation(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        return string.Equals(parsed.Host, VirtualHost, StringComparison.OrdinalIgnoreCase) &&
               (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp);
    }

    private static double Finite(double value) =>
        double.IsNaN(value) || double.IsInfinity(value) ? 0 : value;

    private sealed class GraphDto
    {
        public List<NodeDto> Nodes { get; set; } = new();
        public List<EdgeDto> Edges { get; set; } = new();
        public List<string> HighlightIds { get; set; } = new();
        public string? SelectedNodeId { get; set; }
        public string? SelectedEdgeKey { get; set; }
    }

    private sealed class NodeDto
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string ProjectId { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string? ClusterId { get; set; }
        public string? ClusterLabel { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    private sealed class EdgeDto
    {
        public string Key { get; set; } = string.Empty;
        public string FromId { get; set; } = string.Empty;
        public string ToId { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public double Score { get; set; }
        public List<string> SharedTerms { get; set; } = new();
    }
}

public sealed class MemoryMapEvent
{
    public string Type { get; set; } = string.Empty;
    public string? NodeId { get; set; }
    public string? EdgeKey { get; set; }
    public double? Fps { get; set; }
    public string? Reason { get; set; }
}
