using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Folio.App.Library;

/// <summary>
/// Cross-project geometric memory stored under LibraryRoot/memory.
/// Indexes grow as library projects gain items; retrieval is local TF-IDF geometry.
/// </summary>
public sealed class GeometricMemoryStore
{
    public const int NeighborCount = 8;
    public const int DefaultTopK = 6;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _libraryRoot;
    private readonly object _gate;

    public GeometricMemoryStore(string libraryRoot)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? throw new ArgumentException("Library root is required.", nameof(libraryRoot))
            : libraryRoot.Trim();
        // Separate instances constructed against the same root (ForLibrary is called fresh at nearly
        // every call site) must share one lock, or they can interleave read-modify-write on memory.json.
        _gate = LibraryRootLocks.GetLock(_libraryRoot);
    }

    public string LibraryRoot => _libraryRoot;
    public string MemoryDirectory => Path.Combine(_libraryRoot, "memory");
    public string IndexPath => Path.Combine(MemoryDirectory, "memory.json");
    public string BriefPath => Path.Combine(MemoryDirectory, "brief.md");

    public static GeometricMemoryStore ForLibrary(LibraryStore store) =>
        new(store.Root);

    public GeometricMemoryIndex Load()
    {
        lock (_gate)
        {
            return LoadUnlocked();
        }
    }

    public void EnsureCurrent(LibraryStore library)
    {
        ArgumentNullException.ThrowIfNull(library);
        lock (_gate)
        {
            var index = LoadUnlocked();
            int expected = CountLibraryItems(library);
            if (index.Nodes.Count != expected || index.SchemaVersion != 1 || !File.Exists(IndexPath))
            {
                RebuildUnlocked(library);
            }
        }
    }

    public void Rebuild(LibraryStore library)
    {
        ArgumentNullException.ThrowIfNull(library);
        lock (_gate)
        {
            RebuildUnlocked(library);
        }
    }

    public void IndexItem(LibraryProject project, LibraryItem item, string markdown)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            if (item.IsLink || item.IsCompanionCopy)
            {
                return;
            }

            var index = LoadUnlocked();
            string nodeId = GeometricMemoryMath.NodeId(project.Id, item.Id);
            string hash = item.ContentHash ?? LibraryContentIdentity.Hash(markdown);
            bool duplicate = index.Nodes.Any(n =>
                !string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(n.ContentHash, hash, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                int removed = index.Nodes.RemoveAll(n =>
                    string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
                if (removed > 0)
                {
                    RecomputeGeometry(index);
                    SaveUnlocked(index);
                }

                return;
            }

            UpsertNode(index, project, item, markdown ?? string.Empty);
            RecomputeGeometry(index);
            SaveUnlocked(index);
        }
    }

    public void RemoveItem(string projectId, string itemId)
    {
        lock (_gate)
        {
            var index = LoadUnlocked();
            string id = GeometricMemoryMath.NodeId(projectId, itemId);
            int removed = index.Nodes.RemoveAll(n =>
                string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return;
            }

            RecomputeGeometry(index);
            SaveUnlocked(index);
        }
    }

    public void RemoveProject(string projectId)
    {
        lock (_gate)
        {
            var index = LoadUnlocked();
            int removed = index.Nodes.RemoveAll(n =>
                string.Equals(n.ProjectId, projectId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return;
            }

            RecomputeGeometry(index);
            SaveUnlocked(index);
        }
    }

    public void RenameProject(string projectId, string newName)
    {
        lock (_gate)
        {
            var index = LoadUnlocked();
            bool changed = false;
            foreach (var node in index.Nodes)
            {
                if (!string.Equals(node.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                node.ProjectName = string.IsNullOrWhiteSpace(newName) ? node.ProjectName : newName.Trim();
                changed = true;
            }

            if (changed)
            {
                SaveUnlocked(index);
            }
        }
    }

    public GeometricMemoryQueryResult Query(
        LibraryStore library,
        string queryText,
        int maxCharacters,
        int topK = DefaultTopK,
        IReadOnlyCollection<string>? excludeNodeIds = null,
        IReadOnlyCollection<string>? excludeProjectIds = null,
        string? mentionText = null,
        int excerptChars = 420,
        int mentionedExcerptChars = 8_000)
    {
        ArgumentNullException.ThrowIfNull(library);
        EnsureCurrent(library);

        GeometricMemoryIndex index;
        lock (_gate)
        {
            index = LoadUnlocked();
        }

        if (index.Nodes.Count == 0 || maxCharacters <= 0)
        {
            return new GeometricMemoryQueryResult(
                Array.Empty<GeometricMemoryHit>(),
                string.Empty,
                "Geometric memory is empty.");
        }

        var excludeNodes = new HashSet<string>(
            excludeNodeIds ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        var excludeProjects = new HashSet<string>(
            excludeProjectIds ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var queryTf = GeometricMemoryMath.BuildTermFrequency(queryText);
        var queryVec = GeometricMemoryMath.Weight(queryTf, index.Idf);

        var ranked = new List<(GeometricMemoryNode Node, double Score)>();
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in index.Nodes)
        {
            if (excludeNodes.Contains(node.Id) || excludeProjects.Contains(node.ProjectId))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(node.ContentHash) && !seenHashes.Add(node.ContentHash))
            {
                continue;
            }

            double score = GeometricMemoryMath.Cosine(
                queryVec,
                GeometricMemoryMath.Weight(node.Tf, index.Idf));
            if (TitleOrTokenMentioned(node, queryText) || TitleOrTokenMentioned(node, mentionText))
            {
                score = Math.Max(score, 0.42);
            }

            if (score >= GeometricMemoryMath.MinQuerySimilarity)
            {
                ranked.Add((node, score));
            }
        }

        var hits = ranked
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Node.Title, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, topK))
            .Select(x =>
            {
                string excerpt = string.Empty;
                try
                {
                    bool mentioned = TitleOrTokenMentioned(x.Node, mentionText) ||
                                     TitleOrTokenMentioned(x.Node, queryText);
                    excerpt = GeometricMemoryMath.MakeExcerpt(
                        library.ReadItemMarkdown(x.Node.ProjectId, x.Node.ItemId),
                        mentioned ? mentionedExcerptChars : excerptChars);
                }
                catch
                {
                    excerpt = x.Node.Blurb;
                }

                return new GeometricMemoryHit(x.Node, x.Score, excerpt);
            })
            .ToList();

        string markdown = FormatHitsMarkdown(hits, maxCharacters);
        string summary = hits.Count == 0
            ? "Geometric memory: no close neighbors."
            : $"Geometric memory: {hits.Count} neighbor(s).";
        return new GeometricMemoryQueryResult(hits, markdown, summary);
    }

    internal static bool TitleOrTokenMentioned(GeometricMemoryNode node, string? text)
    {
        if (node is null || string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(node.Title))
        {
            return false;
        }

        if (node.Title.Length >= 6 &&
            text.Contains(node.Title, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string token in node.Title.Split(
                     new[] { ' ', '\t', '-', '_', ':', ',', '.', '/', '\\', '(', ')', '[', ']' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Length >= 5 && text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void RebuildUnlocked(LibraryStore library)
    {
        var index = new GeometricMemoryIndex
        {
            SchemaVersion = 1,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };

        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in library.ListProjects())
        {
            foreach (var item in project.Items)
            {
                if (item.IsLink || item.IsCompanionCopy)
                {
                    continue;
                }

                string markdown;
                try
                {
                    markdown = library.ReadItemMarkdown(project.Id, item.Id);
                }
                catch
                {
                    continue;
                }

                string hash = item.ContentHash ?? LibraryContentIdentity.Hash(markdown);
                if (!seenHashes.Add(hash))
                {
                    continue;
                }

                UpsertNode(index, project, item, markdown);
            }
        }

        RecomputeGeometry(index);
        SaveUnlocked(index);
    }

    private static void UpsertNode(
        GeometricMemoryIndex index,
        LibraryProject project,
        LibraryItem item,
        string markdown)
    {
        string id = GeometricMemoryMath.NodeId(project.Id, item.Id);
        index.Nodes.RemoveAll(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));

        var tf = GeometricMemoryMath.BuildTermFrequency(markdown, item.Title);
        index.Nodes.Add(new GeometricMemoryNode
        {
            Id = id,
            ProjectId = project.Id,
            ProjectName = project.Name,
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
            Blurb = item.Blurb ?? ProjectAgentSync.MakeBlurb(markdown),
            Concepts = GeometricMemoryMath.TopConcepts(tf),
            Tf = tf,
            ContentHash = item.ContentHash ?? LibraryContentIdentity.Hash(markdown),
        });
    }

    private static void RecomputeGeometry(GeometricMemoryIndex index)
    {
        index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
        var weighted = index.Nodes.ToDictionary(
            n => n.Id,
            n => GeometricMemoryMath.Weight(n.Tf, index.Idf),
            StringComparer.OrdinalIgnoreCase);

        foreach (var node in index.Nodes)
        {
            var vec = weighted[node.Id];
            (node.X, node.Y) = GeometricMemoryMath.Project2D(vec);
            node.Neighbors = index.Nodes
                .Where(other => !string.Equals(other.Id, node.Id, StringComparison.OrdinalIgnoreCase))
                .Select(other => new GeometricNeighbor
                {
                    NodeId = other.Id,
                    Similarity = GeometricMemoryMath.Cosine(vec, weighted[other.Id]),
                })
                .Where(n => n.Similarity > 0)
                .OrderByDescending(n => n.Similarity)
                .Take(NeighborCount)
                .ToList();
        }

        index.NodeCount = index.Nodes.Count;
        index.UpdatedUtc = DateTimeOffset.UtcNow;
    }

    private GeometricMemoryIndex LoadUnlocked()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return new GeometricMemoryIndex();
            }

            string json = File.ReadAllText(IndexPath);
            return JsonSerializer.Deserialize<GeometricMemoryIndex>(json, JsonOptions)
                ?? new GeometricMemoryIndex();
        }
        catch
        {
            return new GeometricMemoryIndex();
        }
    }

    private void SaveUnlocked(GeometricMemoryIndex index)
    {
        Directory.CreateDirectory(MemoryDirectory);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(index, JsonOptions));
        File.WriteAllText(BriefPath, FormatBrief(index));
    }

    private static int CountLibraryItems(LibraryStore library)
    {
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int unique = 0;
        foreach (var project in library.ListProjects())
        {
            foreach (var item in project.Items)
            {
                if (item.IsLink || item.IsCompanionCopy)
                {
                    continue;
                }

                string hash = item.ContentHash ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(hash) && !hashes.Add(hash))
                {
                    continue;
                }

                unique++;
            }
        }

        return unique;
    }

    private static string FormatHitsMarkdown(IReadOnlyList<GeometricMemoryHit> hits, int maxCharacters)
    {
        if (hits.Count == 0 || maxCharacters <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Cross-project neighbors from Folio geometric memory.");
        sb.AppendLine("Use these as supporting context; do not treat proximity as proof.");
        sb.AppendLine();

        foreach (var hit in hits)
        {
            var section = new StringBuilder();
            section.AppendLine(
                $"### {hit.Node.Title} ({hit.Node.Kind}) · {hit.Node.ProjectName}");
            section.AppendLine(
                $"- Memory id: `{hit.Node.Id}`");
            section.AppendLine(
                $"- Similarity: {hit.Similarity:0.000}  ·  map: ({hit.Node.X:0.00}, {hit.Node.Y:0.00})");
            if (hit.Node.Concepts.Count > 0)
            {
                section.AppendLine($"- Concepts: {string.Join(", ", hit.Node.Concepts)}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Node.Blurb))
            {
                section.AppendLine($"- Blurb: {hit.Node.Blurb}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Excerpt))
            {
                section.AppendLine();
                section.AppendLine(hit.Excerpt.Trim());
            }

            section.AppendLine();
            string chunk = section.ToString();
            if (sb.Length + chunk.Length > maxCharacters)
            {
                int remaining = maxCharacters - sb.Length;
                if (remaining > 80)
                {
                    sb.Append(chunk.AsSpan(0, remaining));
                    sb.AppendLine();
                    sb.AppendLine("…(truncated)");
                }

                break;
            }

            sb.Append(chunk);
        }

        string text = sb.ToString().TrimEnd();
        if (text.Length <= maxCharacters)
        {
            return text;
        }

        return text[..Math.Max(0, maxCharacters - 15)].TrimEnd() + "\n…(truncated)";
    }

    private static string FormatBrief(GeometricMemoryIndex index)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Folio geometric memory");
        sb.AppendLine();
        sb.AppendLine("Common cross-project memory. Read this brief first; open library files by project/item id only when needed.");
        sb.AppendLine("Also read ../guidance/FOLIO.md, RULES.md, and MORAL.md before research or red-team.");
        sb.AppendLine();
        sb.AppendLine($"- Nodes: {index.NodeCount}");
        sb.AppendLine($"- Updated: {index.UpdatedUtc:yyyy-MM-dd HH:mm}Z");
        sb.AppendLine();
        sb.AppendLine("## Map");
        sb.AppendLine();

        foreach (var node in index.Nodes.OrderBy(n => n.ProjectName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase))
        {
            string concepts = node.Concepts.Count > 0 ? $" — {string.Join(", ", node.Concepts)}" : string.Empty;
            sb.AppendLine(
                $"- `{node.Id}` {node.Title} ({node.Kind}) · {node.ProjectName} · ({node.X:0.00}, {node.Y:0.00}){concepts}");
        }

        return sb.ToString();
    }
}
