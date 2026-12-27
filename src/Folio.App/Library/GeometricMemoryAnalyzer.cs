using System.Text;

namespace Folio.App.Library;

internal sealed record GeometricMemoryAnalysisLine(
    string Section,
    string Text,
    IReadOnlyList<string> NodeIds);

internal sealed class GeometricMemoryAnalysisReport
{
    public string Method { get; init; } = string.Empty;
    public IReadOnlyList<GeometricMemoryAnalysisLine> Lines { get; init; } = Array.Empty<GeometricMemoryAnalysisLine>();

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Folio memory analysis");
        sb.AppendLine();
        sb.AppendLine(Method);
        sb.AppendLine();
        string? section = null;
        foreach (var line in Lines)
        {
            if (!string.Equals(section, line.Section, StringComparison.Ordinal))
            {
                section = line.Section;
                sb.AppendLine("## " + section);
                sb.AppendLine();
            }

            sb.AppendLine("- " + line.Text);
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }
}

/// <summary>
/// Local, deterministic reading of the geometric-memory snapshot.
/// No model call and no network.
/// </summary>
internal static class GeometricMemoryAnalyzer
{
    public const double NearDuplicateScore = 0.90;
    public const string MethodText =
        "Method: local TF-IDF clusters, similarity edges, shared terms, and library origin. " +
        "Limits: this is term overlap, not understanding. Dutch and English meet only through shared words. " +
        "A gap is a question for thought, not a finding. Neighbours are nearby, not proven. " +
        "The 3D map is a projection; the lines carry the similarity.";

    public static GeometricMemoryAnalysisReport Analyze(LibraryStore library, GeometricMemoryStore memory)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(memory);
        memory.EnsureCurrent(library);
        memory.ComputeLayout(library);
        var index = memory.Load();
        var lines = new List<GeometricMemoryAnalysisLine>();
        var nodes = index.Nodes
            .OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var byId = nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);

        AddThemes(lines, index, nodes);
        AddBridges(lines, nodes, byId);
        AddOrphans(lines, nodes);
        AddNearDuplicates(lines, library, index, nodes);
        AddGaps(lines, index, nodes);
        AddSourceBalance(lines, nodes, memory);
        AddHealth(lines, library, memory, index);

        return new GeometricMemoryAnalysisReport
        {
            Method = MethodText,
            Lines = lines,
        };
    }

    public static IReadOnlyList<SessionSource> ToSessionSources(
        LibraryStore store,
        GeometricMemoryIndex index,
        IEnumerable<string> nodeIds)
    {
        var sources = new List<SessionSource>();
        foreach (string id in nodeIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var node = index.Nodes.FirstOrDefault(n =>
                string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            if (node is null)
            {
                continue;
            }

            sources.Add(SessionSourceIngest.FromMemoryHit(
                store,
                new GeometricMemoryHit(node, 0, node.Blurb),
                fullerText: true));
        }

        return sources;
    }

    public static LibraryItem SaveReportHidden(LibraryStore store, string markdown)
    {
        var memoryLibrary = new MemoryLibraryStore(store);
        var item = memoryLibrary.Save(
            "Memory analysis",
            markdown,
            LibraryItemKind.Note,
            sourceHint: "folio-memory-analysis",
            restoreHidden: false);
        var project = memoryLibrary.FindProject();
        if (project is not null)
        {
            store.HideFromMemory(project.Id, item.Id);
        }

        return item;
    }

    private static void AddThemes(
        List<GeometricMemoryAnalysisLine> lines,
        GeometricMemoryIndex index,
        List<GeometricMemoryNode> nodes)
    {
        var groups = nodes
            .GroupBy(n => string.IsNullOrWhiteSpace(n.ClusterId) ? "solo-" + n.Id : n.ClusterId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var members = group.OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase).ToList();
            string label = members.Select(n => n.ClusterLabel).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
                           ?? members[0].Title;
            var terms = DistinctiveTerms(members, index);
            var central = members
                .OrderByDescending(n => n.Neighbors.Count)
                .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                .First();
            lines.Add(new GeometricMemoryAnalysisLine(
                "Themes",
                $"{label}: {members.Count} item(s); distinctive terms {Join(terms)}; central item {central.Title}.",
                members.Select(n => n.Id).ToList()));
        }
    }

    private static void AddBridges(
        List<GeometricMemoryAnalysisLine> lines,
        List<GeometricMemoryNode> nodes,
        IReadOnlyDictionary<string, GeometricMemoryNode> byId)
    {
        foreach (var node in nodes)
        {
            var neighborNodes = node.Neighbors
                .Select(n => byId.TryGetValue(n.NodeId, out var other) ? other : null)
                .Where(n => n is not null)
                .Cast<GeometricMemoryNode>()
                .ToList();
            var projects = neighborNodes.Select(n => n.ProjectId).Append(node.ProjectId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var clusters = neighborNodes.Select(n => n.ClusterId ?? n.Id).Append(node.ClusterId ?? node.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (projects.Count < 2 && clusters.Count < 2)
            {
                continue;
            }

            var ids = neighborNodes.Select(n => n.Id).Prepend(node.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            lines.Add(new GeometricMemoryAnalysisLine(
                "Bridges",
                $"{node.Title} joins {projects.Count} project(s) and {clusters.Count} cluster(s).",
                ids));
        }
    }

    private static void AddOrphans(List<GeometricMemoryAnalysisLine> lines, List<GeometricMemoryNode> nodes)
    {
        foreach (var node in nodes.Where(n => n.Neighbors.Count == 0 ||
                                              n.Neighbors.All(nb => nb.Similarity < GeometricMemoryMath.MinQuerySimilarity)))
        {
            lines.Add(new GeometricMemoryAnalysisLine(
                "Orphans",
                $"{node.Title} has no meaningful connection.",
                new[] { node.Id }));
        }
    }

    private static void AddNearDuplicates(
        List<GeometricMemoryAnalysisLine> lines,
        LibraryStore library,
        GeometricMemoryIndex index,
        List<GeometricMemoryNode> nodes)
    {
        var bodyTf = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            try
            {
                bodyTf[node.Id] = GeometricMemoryMath.BuildMemoryTermFrequency(
                    library.ReadItemMarkdown(node.ProjectId, node.ItemId));
            }
            catch
            {
                bodyTf[node.Id] = node.Tf;
            }
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            for (int j = i + 1; j < nodes.Count; j++)
            {
                double score = GeometricMemoryMath.Cosine(
                    GeometricMemoryMath.Weight(bodyTf[nodes[i].Id], index.Idf),
                    GeometricMemoryMath.Weight(bodyTf[nodes[j].Id], index.Idf));
                if (score < NearDuplicateScore)
                {
                    continue;
                }

                lines.Add(new GeometricMemoryAnalysisLine(
                    "Near-duplicates",
                    $"{nodes[i].Title} and {nodes[j].Title} score {score:0.000}. Hide is optional and keeps the library item.",
                    new[] { nodes[i].Id, nodes[j].Id }));
            }
        }
    }

    private static void AddGaps(
        List<GeometricMemoryAnalysisLine> lines,
        GeometricMemoryIndex index,
        List<GeometricMemoryNode> nodes)
    {
        var clusters = nodes
            .GroupBy(n => n.ClusterId ?? n.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 1)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var edgePairs = index.Edges
            .Where(e => e.Kind == GeometricEdgeKind.Similar && e.Score >= GeometricMemoryLayout.SimilarThreshold)
            .Select(e => PairKey(e.FromId, e.ToId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < clusters.Count; i++)
        {
            for (int j = i + 1; j < clusters.Count; j++)
            {
                var left = clusters[i].ToList();
                var right = clusters[j].ToList();
                bool connected = left.Any(a => right.Any(b => edgePairs.Contains(PairKey(a.Id, b.Id))));
                if (connected)
                {
                    continue;
                }

                var shared = left.SelectMany(n => n.Tf.Keys)
                    .Intersect(right.SelectMany(n => n.Tf.Keys), StringComparer.Ordinal)
                    .OrderByDescending(t => index.Idf.TryGetValue(t, out double idf) ? idf : 1.0)
                    .ThenBy(t => t, StringComparer.Ordinal)
                    .Take(4)
                    .ToList();
                if (shared.Count == 0)
                {
                    continue;
                }

                string leftLabel = left[0].ClusterLabel ?? left[0].Title;
                string rightLabel = right[0].ClusterLabel ?? right[0].Title;
                var ids = left.Concat(right).Select(n => n.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                lines.Add(new GeometricMemoryAnalysisLine(
                    "Possible gaps",
                    $"How might {leftLabel} relate to {rightLabel}? They share {Join(shared)}, but no strong connection is stored. This is a question, not a finding.",
                    ids));
            }
        }
    }

    private static void AddSourceBalance(
        List<GeometricMemoryAnalysisLine> lines, List<GeometricMemoryNode> nodes, GeometricMemoryStore memory)
    {
        foreach (var group in nodes.GroupBy(n => n.ClusterId ?? n.Id, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            int sources = group.Count(n => GeometricMemoryPassages.IsOriginalSource(n, memory.FactsFor(n.ItemId)?.Publication));
            int modelMade = group.Count() - sources;
            string label = group.Select(n => n.ClusterLabel).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
                           ?? group.First().Title;
            lines.Add(new GeometricMemoryAnalysisLine(
                "Source balance",
                $"{label}: {sources} original source(s), {modelMade} model-made item(s).",
                group.Select(n => n.Id).ToList()));
        }
    }

    private static void AddHealth(
        List<GeometricMemoryAnalysisLine> lines,
        LibraryStore library,
        GeometricMemoryStore memory,
        GeometricMemoryIndex index)
    {
        lines.Add(new GeometricMemoryAnalysisLine(
            "Health",
            $"Skipped items: {index.Skipped.Count}.",
            Array.Empty<string>()));

        int empty = 0;
        int boilerplate = 0;
        foreach (var node in index.Nodes)
        {
            try
            {
                string markdown = library.ReadItemMarkdown(node.ProjectId, node.ItemId);
                if (string.IsNullOrWhiteSpace(markdown))
                {
                    empty++;
                }
            }
            catch
            {
                empty++;
            }

            if (node.Concepts.Any(c =>
                    c.Contains("winkelwagen", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("checkout", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("cookie", StringComparison.OrdinalIgnoreCase)))
            {
                boilerplate++;
            }
        }

        lines.Add(new GeometricMemoryAnalysisLine("Health", $"Empty items: {empty}.", Array.Empty<string>()));
        lines.Add(new GeometricMemoryAnalysisLine(
            "Health",
            $"Boilerplate-heavy imports: {boilerplate}.",
            Array.Empty<string>()));
        lines.Add(new GeometricMemoryAnalysisLine(
            "Health",
            $"Index size: {index.NodeCount} node(s); passages {index.Passages.Count}.",
            Array.Empty<string>()));
        lines.Add(new GeometricMemoryAnalysisLine(
            "Health",
            $"Last update: {index.UpdatedUtc:yyyy-MM-dd HH:mm} UTC.",
            Array.Empty<string>()));
    }

    private static List<string> DistinctiveTerms(List<GeometricMemoryNode> members, GeometricMemoryIndex index)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var node in members)
        {
            foreach (var pair in GeometricMemoryMath.Weight(node.Tf, index.Idf))
            {
                scores[pair.Key] = scores.GetValueOrDefault(pair.Key) + pair.Value;
            }
        }

        return scores
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(4)
            .Select(p => p.Key)
            .ToList();
    }

    private static string Join(IReadOnlyList<string> terms) =>
        terms.Count == 0 ? "(none)" : string.Join(", ", terms);

    private static string PairKey(string a, string b) =>
        string.Compare(a, b, StringComparison.OrdinalIgnoreCase) <= 0 ? a + "|" + b : b + "|" + a;
}
