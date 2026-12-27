using System.Security.Cryptography;
using System.Text;

namespace Folio.App.Library;

/// <summary>
/// Deterministic 3D layout and typed edges for the memory map.
/// Positions are an overview; edges carry similarity.
/// </summary>
internal static class GeometricMemoryLayout
{
    public const int LayoutVersion = 1;
    public const int LayoutSeed = 20261226;
    public const double SimilarThreshold = 0.08;
    public const int MaxSimilarEdgesPerNode = 6;
    public const int ForceSteps = 4;
    public const int IncrementalForceSteps = 2;
    public const int BarnesHutThreshold = 2000;

    public static void Apply(
        LibraryStore library,
        GeometricMemoryIndex index,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(index);

        var previous = index.Nodes.ToDictionary(
            n => n.Id,
            n => (n.X, n.Y, n.Z),
            StringComparer.OrdinalIgnoreCase);
        bool incremental = index.LayoutVersion == LayoutVersion &&
                           index.Nodes.Any(n => HasPosition(n));

        var weighted = index.Nodes.ToDictionary(
            n => n.Id,
            n => GeometricMemoryMath.Weight(n.Tf, index.Idf),
            StringComparer.OrdinalIgnoreCase);

        BuildEdges(library, index, weighted);
        AssignClusters(index);
        LayoutNodes(index, weighted, previous, incremental, cancellationToken);
        SeparateOverlaps(index);
        index.LayoutVersion = LayoutVersion;
        Sanitize(index);
    }

    public static double NeighborPreservation(GeometricMemoryIndex index, bool useLegacyProjection)
    {
        if (index.Nodes.Count < 3)
        {
            return 1;
        }

        var weighted = index.Nodes.ToDictionary(
            n => n.Id,
            n => GeometricMemoryMath.Weight(n.Tf, index.Idf),
            StringComparer.OrdinalIgnoreCase);
        var positions = index.Nodes.ToDictionary(
            n => n.Id,
            n =>
            {
                if (!useLegacyProjection)
                {
                    return (n.X, n.Y, n.Z);
                }

                var (x, y) = GeometricMemoryMath.Project2D(weighted[n.Id]);
                return (x, y, 0.0);
            },
            StringComparer.OrdinalIgnoreCase);

        var titles = index.Nodes.ToDictionary(
            n => n.Id,
            n => n.Title ?? n.Id,
            StringComparer.OrdinalIgnoreCase);
        int hits = 0;
        int total = 0;
        foreach (var node in index.Nodes)
        {
            var truth = index.Nodes
                .Where(o => !string.Equals(o.Id, node.Id, StringComparison.OrdinalIgnoreCase))
                .Select(o => (o.Id, Title: titles[o.Id], Score: GeometricMemoryMath.Cosine(weighted[node.Id], weighted[o.Id])))
                .OrderByDescending(p => p.Score)
                .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
                .Take(5)
                .Select(p => p.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mapped = index.Nodes
                .Where(o => !string.Equals(o.Id, node.Id, StringComparison.OrdinalIgnoreCase))
                .Select(o => (o.Id, Title: titles[o.Id], Dist: Distance(positions[node.Id], positions[o.Id])))
                .OrderBy(p => p.Dist)
                .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
                .Take(5)
                .Select(p => p.Id);
            hits += mapped.Count(truth.Contains);
            total += truth.Count;
        }

        return total == 0 ? 1 : hits / (double)total;
    }

    public static bool HasNaN(GeometricMemoryIndex index) =>
        index.Nodes.Any(n => !IsFinite(n.X) || !IsFinite(n.Y) || !IsFinite(n.Z));

    private static void BuildEdges(
        LibraryStore library,
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, Dictionary<string, double>> weighted)
    {
        var edges = new List<GeometricMemoryEdge>();
        var byItemId = index.Nodes
            .GroupBy(n => n.ItemId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var similar = new List<GeometricMemoryEdge>();
        foreach (var node in index.Nodes)
        {
            foreach (var neighbor in node.Neighbors
                         .Where(n => n.Similarity >= SimilarThreshold)
                         .OrderByDescending(n => n.Similarity)
                         .ThenBy(n => n.NodeId, StringComparer.OrdinalIgnoreCase)
                         .Take(MaxSimilarEdgesPerNode))
            {
                if (!weighted.TryGetValue(neighbor.NodeId, out var other))
                {
                    continue;
                }

                similar.Add(new GeometricMemoryEdge
                {
                    FromId = node.Id,
                    ToId = neighbor.NodeId,
                    Kind = GeometricEdgeKind.Similar,
                    Score = neighbor.Similarity,
                    SharedTerms = SharedTerms(weighted[node.Id], other, index.Idf),
                });
            }
        }

        var degree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var edge in similar
                     .OrderByDescending(e => e.Score)
                     .ThenBy(e => e.FromId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(e => e.ToId, StringComparer.OrdinalIgnoreCase))
        {
            string key = UndirectedKey(edge.FromId, edge.ToId);
            if (!seen.Add(key))
            {
                continue;
            }

            int fromDegree = degree.GetValueOrDefault(edge.FromId);
            int toDegree = degree.GetValueOrDefault(edge.ToId);
            if (fromDegree >= MaxSimilarEdgesPerNode || toDegree >= MaxSimilarEdgesPerNode)
            {
                continue;
            }

            degree[edge.FromId] = fromDegree + 1;
            degree[edge.ToId] = toDegree + 1;
            edges.Add(edge);
        }

        foreach (var project in library.ListProjects())
        {
            foreach (var item in project.Items)
            {
                if (item.IsCompanionCopy)
                {
                    continue;
                }

                string fromId = item.IsLink
                    ? GeometricMemoryMath.NodeId(item.LinkedProjectId!, item.LinkedItemId!)
                    : GeometricMemoryMath.NodeId(project.Id, item.Id);
                var fromNode = index.Nodes.FirstOrDefault(n =>
                    string.Equals(n.Id, fromId, StringComparison.OrdinalIgnoreCase));
                if (fromNode is null)
                {
                    continue;
                }

                foreach (string parentId in item.DerivedFromItemIds)
                {
                    if (!byItemId.TryGetValue(parentId, out var parents))
                    {
                        continue;
                    }

                    foreach (var parent in parents)
                    {
                        edges.Add(new GeometricMemoryEdge
                        {
                            FromId = fromNode.Id,
                            ToId = parent.Id,
                            Kind = GeometricEdgeKind.DerivedFrom,
                            Score = 1,
                            SharedTerms = SharedTerms(weighted[fromNode.Id], weighted[parent.Id], index.Idf),
                        });
                    }
                }

                if (item.IsLink)
                {
                    var linkedHere = index.Nodes.FirstOrDefault(n =>
                        string.Equals(n.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(n.ItemId, item.Id, StringComparison.OrdinalIgnoreCase));
                    if (linkedHere is not null)
                    {
                        edges.Add(new GeometricMemoryEdge
                        {
                            FromId = fromNode.Id,
                            ToId = linkedHere.Id,
                            Kind = GeometricEdgeKind.Linked,
                            Score = 1,
                        });
                    }
                }
            }
        }

        var byHash = index.Nodes
            .Where(n => !string.IsNullOrWhiteSpace(n.ContentHash))
            .GroupBy(n => n.ContentHash!, StringComparer.OrdinalIgnoreCase);
        foreach (var group in byHash)
        {
            var members = group.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < members.Count; i++)
            {
                for (int j = i + 1; j < members.Count; j++)
                {
                    edges.Add(new GeometricMemoryEdge
                    {
                        FromId = members[i].Id,
                        ToId = members[j].Id,
                        Kind = GeometricEdgeKind.Linked,
                        Score = 1,
                        SharedTerms = SharedTerms(weighted[members[i].Id], weighted[members[j].Id], index.Idf),
                    });
                }
            }
        }

        index.Edges = edges
            .GroupBy(e => $"{e.Kind}|{UndirectedKey(e.FromId, e.ToId)}|{e.FromId}|{e.ToId}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(e => e.Kind)
            .ThenBy(e => e.FromId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.ToId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AssignClusters(GeometricMemoryIndex index)
    {
        var labels = index.Nodes.ToDictionary(n => n.Id, n => n.Id, StringComparer.OrdinalIgnoreCase);
        var similar = index.Edges.Where(e => e.Kind == GeometricEdgeKind.Similar).ToList();
        var ordered = index.Nodes.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase).ToList();
        for (int iter = 0; iter < 8; iter++)
        {
            foreach (var node in ordered)
            {
                var votes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    [labels[node.Id]] = 0.01,
                };
                foreach (var edge in similar)
                {
                    string? other = null;
                    if (string.Equals(edge.FromId, node.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        other = edge.ToId;
                    }
                    else if (string.Equals(edge.ToId, node.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        other = edge.FromId;
                    }

                    if (other is null || !labels.TryGetValue(other, out string? label))
                    {
                        continue;
                    }

                    votes[label] = votes.GetValueOrDefault(label) + Math.Max(0.01, edge.Score);
                }

                labels[node.Id] = votes
                    .OrderByDescending(p => p.Value)
                    .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                    .First()
                    .Key;
            }
        }

        var groups = labels.GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var group in groups)
        {
            var members = index.Nodes.Where(n => group.Any(g =>
                string.Equals(g.Key, n.Id, StringComparison.OrdinalIgnoreCase))).ToList();
            string name = ClusterName(members, index);
            string clusterId = "c-" + StableHash(group.Key).ToString("x8");
            foreach (var node in members)
            {
                node.ClusterId = clusterId;
                node.ClusterLabel = name;
            }
        }
    }

    private static string ClusterName(List<GeometricMemoryNode> members, GeometricMemoryIndex index)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var node in members)
        {
            foreach (var pair in GeometricMemoryMath.Weight(node.Tf, index.Idf))
            {
                scores[pair.Key] = scores.GetValueOrDefault(pair.Key) + pair.Value;
            }
        }

        var top = scores
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(3)
            .Select(p => p.Key)
            .ToList();
        return top.Count == 0 ? "cluster" : string.Join(", ", top);
    }

    private static void LayoutNodes(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, Dictionary<string, double>> weighted,
        IReadOnlyDictionary<string, (double X, double Y, double Z)> previous,
        bool incremental,
        CancellationToken cancellationToken)
    {
        var nodes = index.Nodes;
        int n = nodes.Count;
        if (n == 0)
        {
            return;
        }

        var pca = PrincipalComponents(nodes.Select(node => weighted[node.Id]).ToList());
        for (int i = 0; i < n; i++)
        {
            var node = nodes[i];
            if (incremental && previous.TryGetValue(node.Id, out var saved) && HasPosition(saved.X, saved.Y, saved.Z))
            {
                node.X = saved.X;
                node.Y = saved.Y;
                node.Z = saved.Z;
                continue;
            }

            if (incremental)
            {
                var neighborIds = index.Edges
                    .Where(e => string.Equals(e.FromId, node.Id, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(e.ToId, node.Id, StringComparison.OrdinalIgnoreCase))
                    .Select(e => string.Equals(e.FromId, node.Id, StringComparison.OrdinalIgnoreCase) ? e.ToId : e.FromId)
                    .Where(id => previous.TryGetValue(id, out var p) && HasPosition(p.X, p.Y, p.Z))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (neighborIds.Count > 0)
                {
                    node.X = neighborIds.Average(id => previous[id].X);
                    node.Y = neighborIds.Average(id => previous[id].Y);
                    node.Z = neighborIds.Average(id => previous[id].Z);
                    Jitter(node, 0.04);
                    continue;
                }
            }

            node.X = pca[i][0];
            node.Y = pca[i][1];
            node.Z = pca[i][2];
            if (!HasPosition(node))
            {
                Jitter(node, 0.2);
            }
        }

        if (!incremental)
        {
            Normalize(index);
        }

        int steps = incremental ? IncrementalForceSteps : ForceSteps;
        RunForces(index, steps, incremental, cancellationToken);
        if (!incremental)
        {
            Normalize(index);
        }
    }

    private static void RunForces(
        GeometricMemoryIndex index,
        int steps,
        bool incremental,
        CancellationToken cancellationToken)
    {
        var nodes = index.Nodes;
        int n = nodes.Count;
        if (n <= 1)
        {
            return;
        }

        var edges = index.Nodes
            .SelectMany(node => node.Neighbors.Take(5).Select(n => new GeometricMemoryEdge
            {
                FromId = node.Id,
                ToId = n.NodeId,
                Kind = GeometricEdgeKind.Similar,
                Score = n.Similarity,
            }))
            .ToList();
        double cooling = incremental ? 0.008 : 0.012;
        bool barnesHut = n > BarnesHutThreshold;
        for (int step = 0; step < steps; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dx = new double[n];
            var dy = new double[n];
            var dz = new double[n];
            var lookup = nodes
                .Select((node, i) => (node.Id, i))
                .ToDictionary(p => p.Id, p => p.i, StringComparer.OrdinalIgnoreCase);

            if (barnesHut)
            {
                ApplyBarnesHutRepulsion(nodes, dx, dy, dz);
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Repel(nodes[i], nodes[j], i, j, dx, dy, dz);
                    }
                }
            }

            foreach (var edge in edges)
            {
                if (!lookup.TryGetValue(edge.FromId, out int i) || !lookup.TryGetValue(edge.ToId, out int j))
                {
                    continue;
                }

                Attract(nodes[i], nodes[j], i, j, edge.Score, dx, dy, dz);
            }

            for (int i = 0; i < n; i++)
            {
                nodes[i].X += Math.Clamp(dx[i] * 0.15, -cooling, cooling);
                nodes[i].Y += Math.Clamp(dy[i] * 0.15, -cooling, cooling);
                nodes[i].Z += Math.Clamp(dz[i] * 0.15, -cooling, cooling);
            }

            cooling *= 0.92;
        }
    }

    private static void ApplyBarnesHutRepulsion(
        List<GeometricMemoryNode> nodes,
        double[] dx,
        double[] dy,
        double[] dz)
    {
        const double cell = 0.25;
        var buckets = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < nodes.Count; i++)
        {
            var key = Cell(nodes[i], cell);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<int>();
                buckets[key] = list;
            }

            list.Add(i);
        }

        foreach (var bucket in buckets.Values)
        {
            double cx = bucket.Average(i => nodes[i].X);
            double cy = bucket.Average(i => nodes[i].Y);
            double cz = bucket.Average(i => nodes[i].Z);
            foreach (int i in bucket)
            {
                foreach (int j in bucket)
                {
                    if (j <= i)
                    {
                        continue;
                    }

                    Repel(nodes[i], nodes[j], i, j, dx, dy, dz);
                }

                foreach (var other in buckets)
                {
                    if (other.Value == bucket)
                    {
                        continue;
                    }

                    double ox = other.Value.Average(k => nodes[k].X);
                    double oy = other.Value.Average(k => nodes[k].Y);
                    double oz = other.Value.Average(k => nodes[k].Z);
                    var proxy = new GeometricMemoryNode { X = ox, Y = oy, Z = oz };
                    Repel(nodes[i], proxy, i, -1, dx, dy, dz, mass: other.Value.Count);
                    _ = (cx, cy, cz);
                }
            }
        }
    }

    private static (int, int, int) Cell(GeometricMemoryNode node, double cell) =>
        ((int)Math.Floor(node.X / cell), (int)Math.Floor(node.Y / cell), (int)Math.Floor(node.Z / cell));

    private static void Repel(
        GeometricMemoryNode a,
        GeometricMemoryNode b,
        int i,
        int j,
        double[] dx,
        double[] dy,
        double[] dz,
        int mass = 1)
    {
        double vx = a.X - b.X;
        double vy = a.Y - b.Y;
        double vz = a.Z - b.Z;
        double dist2 = (vx * vx) + (vy * vy) + (vz * vz) + 1e-6;
        double dist = Math.Sqrt(dist2);
        double force = 0.02 * mass / dist2;
        dx[i] += force * vx / dist;
        dy[i] += force * vy / dist;
        dz[i] += force * vz / dist;
        if (j >= 0)
        {
            dx[j] -= force * vx / dist;
            dy[j] -= force * vy / dist;
            dz[j] -= force * vz / dist;
        }
    }

    private static void Attract(
        GeometricMemoryNode a,
        GeometricMemoryNode b,
        int i,
        int j,
        double score,
        double[] dx,
        double[] dy,
        double[] dz)
    {
        double vx = b.X - a.X;
        double vy = b.Y - a.Y;
        double vz = b.Z - a.Z;
        double dist = Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz)) + 1e-6;
        double force = 0.08 * Math.Max(0.05, score) * dist;
        dx[i] += force * vx / dist;
        dy[i] += force * vy / dist;
        dz[i] += force * vz / dist;
        dx[j] -= force * vx / dist;
        dy[j] -= force * vy / dist;
        dz[j] -= force * vz / dist;
    }

    private static double[][] PrincipalComponents(List<Dictionary<string, double>> docs)
    {
        int n = docs.Count;
        var result = new double[n][];
        for (int i = 0; i < n; i++)
        {
            result[i] = new double[3];
        }

        if (n == 0)
        {
            return result;
        }

        var terms = docs.SelectMany(d => d.Keys).Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();
        if (terms.Count == 0)
        {
            for (int i = 0; i < n; i++)
            {
                result[i][0] = ((i % 5) - 2) * 0.05;
            }

            return result;
        }

        var matrix = new double[n][];
        var mean = new double[terms.Count];
        for (int i = 0; i < n; i++)
        {
            matrix[i] = new double[terms.Count];
            for (int t = 0; t < terms.Count; t++)
            {
                matrix[i][t] = docs[i].GetValueOrDefault(terms[t]);
                mean[t] += matrix[i][t];
            }
        }

        for (int t = 0; t < terms.Count; t++)
        {
            mean[t] /= n;
            for (int i = 0; i < n; i++)
            {
                matrix[i][t] -= mean[t];
            }
        }

        var rng = new Random(LayoutSeed);
        var components = new List<double[]>();
        for (int c = 0; c < 3; c++)
        {
            var vector = new double[terms.Count];
            for (int t = 0; t < terms.Count; t++)
            {
                vector[t] = rng.NextDouble() - 0.5;
            }

            Normalize(vector);
            for (int iter = 0; iter < 18; iter++)
            {
                var scores = new double[n];
                for (int i = 0; i < n; i++)
                {
                    scores[i] = Dot(matrix[i], vector);
                }

                var next = new double[terms.Count];
                for (int i = 0; i < n; i++)
                {
                    for (int t = 0; t < terms.Count; t++)
                    {
                        next[t] += matrix[i][t] * scores[i];
                    }
                }

                foreach (var previous in components)
                {
                    double proj = Dot(next, previous);
                    for (int t = 0; t < terms.Count; t++)
                    {
                        next[t] -= proj * previous[t];
                    }
                }

                if (Norm(next) <= 1e-12)
                {
                    break;
                }

                Normalize(next);
                vector = next;
            }

            components.Add(vector);
            for (int i = 0; i < n; i++)
            {
                result[i][c] = Dot(matrix[i], vector);
            }
        }

        return result;
    }

    private static List<string> SharedTerms(
        Dictionary<string, double> a,
        Dictionary<string, double> b,
        IReadOnlyDictionary<string, double> idf)
    {
        return a.Keys.Intersect(b.Keys, StringComparer.Ordinal)
            .Select(term => (term, Score: Math.Min(a[term], b[term]) * idf.GetValueOrDefault(term, 1)))
            .OrderByDescending(p => p.Score)
            .ThenBy(p => p.term, StringComparer.Ordinal)
            .Take(4)
            .Select(p => p.term)
            .ToList();
    }

    private static void Normalize(GeometricMemoryIndex index)
    {
        if (index.Nodes.Count == 0)
        {
            return;
        }

        double max = index.Nodes.Max(n => Math.Sqrt((n.X * n.X) + (n.Y * n.Y) + (n.Z * n.Z)));
        if (max <= 1e-9)
        {
            foreach (var node in index.Nodes)
            {
                Jitter(node, 0.15);
            }

            return;
        }

        foreach (var node in index.Nodes)
        {
            node.X /= max;
            node.Y /= max;
            node.Z /= max;
        }
    }

    /// <summary>
    /// Near-duplicate items share a TF-IDF point, so the map would stack them.
    /// Spread stacked nodes on a small deterministic spiral so each item can be seen and picked.
    /// </summary>
    private static void SeparateOverlaps(GeometricMemoryIndex index)
    {
        const double stackDistance = 0.02;
        const double spacing = 0.18;
        var ordered = index.Nodes
            .OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in ordered)
        {
            if (!used.Add(seed.Id))
            {
                continue;
            }

            var group = new List<GeometricMemoryNode> { seed };
            foreach (var other in ordered)
            {
                if (used.Contains(other.Id))
                {
                    continue;
                }

                if (Distance((seed.X, seed.Y, seed.Z), (other.X, other.Y, other.Z)) <= stackDistance)
                {
                    used.Add(other.Id);
                    group.Add(other);
                }
            }

            if (group.Count < 2)
            {
                continue;
            }

            double cx = group.Average(n => n.X);
            double cy = group.Average(n => n.Y);
            double cz = group.Average(n => n.Z);
            for (int i = 0; i < group.Count; i++)
            {
                double theta = i * 2.399963229728653;
                double radius = spacing * Math.Sqrt(i);
                group[i].X = cx + (radius * Math.Cos(theta));
                group[i].Y = cy + (radius * Math.Sin(theta));
                group[i].Z = cz + (spacing * 0.42 * Math.Sin(theta * 0.5));
            }
        }
    }

    private static void Sanitize(GeometricMemoryIndex index)
    {
        foreach (var node in index.Nodes)
        {
            if (!IsFinite(node.X))
            {
                node.X = 0;
            }

            if (!IsFinite(node.Y))
            {
                node.Y = 0;
            }

            if (!IsFinite(node.Z))
            {
                node.Z = 0;
            }
        }
    }

    private static void Jitter(GeometricMemoryNode node, double scale)
    {
        int hash = StableHash(node.Id);
        node.X += (((hash & 255) / 255.0) - 0.5) * scale;
        node.Y += ((((hash >> 8) & 255) / 255.0) - 0.5) * scale;
        node.Z += ((((hash >> 16) & 255) / 255.0) - 0.5) * scale;
    }

    private static bool HasPosition(GeometricMemoryNode node) => HasPosition(node.X, node.Y, node.Z);

    private static bool HasPosition(double x, double y, double z) =>
        IsFinite(x) && IsFinite(y) && IsFinite(z) && ((x * x) + (y * y) + (z * z)) > 1e-12;

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private static double Distance((double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        double dz = a.Z - b.Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    private static string UndirectedKey(string a, string b) =>
        string.Compare(a, b, StringComparison.OrdinalIgnoreCase) <= 0 ? a + "|" + b : b + "|" + a;

    private static int StableHash(string text)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty));
        return BitConverter.ToInt32(bytes, 0);
    }

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    private static double Norm(double[] values) => Math.Sqrt(Dot(values, values));

    private static void Normalize(double[] values)
    {
        double norm = Norm(values);
        if (norm <= 1e-12)
        {
            return;
        }

        for (int i = 0; i < values.Length; i++)
        {
            values[i] /= norm;
        }
    }
}
