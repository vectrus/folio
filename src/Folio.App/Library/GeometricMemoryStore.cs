using System.Collections.Concurrent;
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
    public const int CurrentSchemaVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly ConcurrentDictionary<string, MemoryRootState> States =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly string _libraryRoot;
    private readonly object _gate;
    private readonly MemoryRootState _state;

    public GeometricMemoryStore(string libraryRoot)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? throw new ArgumentException("Library root is required.", nameof(libraryRoot))
            : libraryRoot.Trim();
        _gate = LibraryRootLocks.GetLock(_libraryRoot);
        _state = States.GetOrAdd(NormalizeRoot(_libraryRoot), static _ => new MemoryRootState());
    }

    public string LibraryRoot => _libraryRoot;
    public string MemoryDirectory => Path.Combine(_libraryRoot, "memory");
    public string IndexPath => Path.Combine(MemoryDirectory, "memory.json");
    public string BackupIndexPath => IndexPath + ".bak";
    public string BriefPath => Path.Combine(MemoryDirectory, "brief.md");
    public string? LastLoadWarning => _state.LoadWarning;

    public static GeometricMemoryStore ForLibrary(LibraryStore store) =>
        new(store.Root);

    internal static void ResetSnapshotsForTests(string? libraryRoot = null)
    {
        if (string.IsNullOrWhiteSpace(libraryRoot))
        {
            States.Clear();
            return;
        }

        States.TryRemove(NormalizeRoot(libraryRoot), out _);
    }

    /// <summary>Dates and replacement mark of an item, or null before the library was read.</summary>
    internal GeometricMemoryItemFacts? FactsFor(string itemId) => _state.Facts.GetValueOrDefault(itemId);

    /// <summary>What happened to the sources of this item, or null when it has none.</summary>
    internal DerivedSourceStatus? SourcesOf(LibraryStore library, GeometricMemoryNode node) =>
        node.DerivedFromItemIds.Count == 0 ? null : new DerivedSources(library, _state.Projects).StatusOf(node.ItemId);

    internal GeometricMemoryItemFacts? CurrentVersionOf(string itemId) =>
        GeometricMemoryTime.CurrentFor(_state.Facts, itemId)?.Facts;

    public GeometricMemoryIndex Load()
    {
        HydrateIfNeeded();
        return _state.Index;
    }

    public void EnsureCurrent(LibraryStore library)
    {
        ArgumentNullException.ThrowIfNull(library);
        lock (_gate)
        {
            EnsureCurrentUnlocked(library, CancellationToken.None);
        }
    }

    public Task EnsureCurrentAsync(LibraryStore library, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCurrent(library);
        }, cancellationToken);

    public void ComputeLayout(LibraryStore library, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        GeometricMemoryIndex snapshot;
        lock (_gate)
        {
            HydrateUnlocked();
            snapshot = CloneIndex(_state.Index);
        }

        GeometricMemoryLayout.Apply(library, snapshot, cancellationToken);

        lock (_gate)
        {
            HydrateUnlocked();
            var current = CloneIndex(_state.Index);
            var laid = snapshot.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var node in current.Nodes)
            {
                if (!laid.TryGetValue(node.Id, out var source))
                {
                    continue;
                }

                node.X = source.X;
                node.Y = source.Y;
                node.Z = source.Z;
                node.ClusterId = source.ClusterId;
                node.ClusterLabel = source.ClusterLabel;
            }

            current.Edges = snapshot.Edges;
            current.LayoutVersion = snapshot.LayoutVersion;
            SaveUnlocked(current);
        }
    }

    public Task ComputeLayoutAsync(LibraryStore library, CancellationToken cancellationToken = default) =>
        Task.Run(() => ComputeLayout(library, cancellationToken), cancellationToken);

    public void Rebuild(LibraryStore library)
    {
        ArgumentNullException.ThrowIfNull(library);
        lock (_gate)
        {
            if (!TryMigrateBackupUnlocked(LoadFromDiskUnlocked()))
            {
                return;
            }

            RebuildUnlocked(library, CancellationToken.None);
        }
    }

    public Task RebuildAsync(LibraryStore library, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            ArgumentNullException.ThrowIfNull(library);
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryMigrateBackupUnlocked(LoadFromDiskUnlocked()))
                {
                    return;
                }

                RebuildUnlocked(library, cancellationToken);
            }
        }, cancellationToken);

    public void IndexItem(LibraryProject project, LibraryItem item, string markdown)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            HydrateUnlocked();
            var current = _state.Index;
            if (current.SchemaVersion < CurrentSchemaVersion && File.Exists(IndexPath))
            {
                if (!TryMigrateBackupUnlocked(current))
                {
                    return;
                }
            }

            if (item.IsLink || item.IsCompanionCopy || item.HiddenFromMemory)
            {
                return;
            }

            string nodeId = GeometricMemoryMath.NodeId(project.Id, item.Id);
            string hash = LibraryContentIdentity.Hash(markdown ?? string.Empty);
            bool duplicate = current.Nodes.Any(n =>
                !string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(n.ContentHash, hash, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                var duplicateIndex = CloneIndex(current);
                int removed = duplicateIndex.Nodes.RemoveAll(n =>
                    string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
                duplicateIndex.ItemFingerprints.Remove(nodeId);
                duplicateIndex.Passages.RemoveAll(p =>
                    string.Equals(p.NodeId, nodeId, StringComparison.OrdinalIgnoreCase));
                if (removed > 0)
                {
                    RecomputeGeometry(duplicateIndex);
                    SaveUnlocked(duplicateIndex);
                }

                return;
            }

            var index = CloneIndex(current, deep: false);

            UpsertNode(index, project, item, markdown ?? string.Empty, hash);
            UpsertPassages(index, nodeId, markdown ?? string.Empty);
            libraryStamp(project.Id, item.Id, out long ticks, out long length);
            index.ItemFingerprints[nodeId] = Fingerprint(project, item, hash, ticks, length);
            index.Skipped.RemoveAll(s =>
                string.Equals(s.ItemId, item.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase));
            RecomputeGeometryIncremental(index, nodeId);
            SaveUnlocked(index);
        }
    }

    public void RemoveItem(string projectId, string itemId)
    {
        lock (_gate)
        {
            HydrateUnlocked();
            var index = CloneIndex(_state.Index);
            string id = GeometricMemoryMath.NodeId(projectId, itemId);
            int removed = index.Nodes.RemoveAll(n =>
                string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            index.ItemFingerprints.Remove(id);
            index.Passages.RemoveAll(p => string.Equals(p.NodeId, id, StringComparison.OrdinalIgnoreCase));
            int skipped = index.Skipped.RemoveAll(s =>
                string.Equals(s.ProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.ItemId, itemId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0 && skipped == 0)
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
            HydrateUnlocked();
            var index = CloneIndex(_state.Index);
            int removed = index.Nodes.RemoveAll(n =>
                string.Equals(n.ProjectId, projectId, StringComparison.OrdinalIgnoreCase));
            index.Passages.RemoveAll(p =>
                p.NodeId.StartsWith(projectId + "/", StringComparison.OrdinalIgnoreCase));
            foreach (string key in index.ItemFingerprints.Keys
                         .Where(k => k.StartsWith(projectId + "/", StringComparison.OrdinalIgnoreCase))
                         .ToList())
            {
                index.ItemFingerprints.Remove(key);
            }

            int skipped = index.Skipped.RemoveAll(s =>
                string.Equals(s.ProjectId, projectId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0 && skipped == 0)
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
            HydrateUnlocked();
            var index = CloneIndex(_state.Index);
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

    /// <summary>
    /// Finds what memory holds about a text. Sessions get strong hits only, or none, with near-duplicates in
    /// one place. <paramref name="includeWeak"/> is for a person who searches and judges the list themselves.
    /// </summary>
    public GeometricMemoryQueryResult Query(
        LibraryStore library,
        string queryText,
        int maxCharacters,
        int topK = DefaultTopK,
        IReadOnlyCollection<string>? excludeNodeIds = null,
        IReadOnlyCollection<string>? excludeProjectIds = null,
        string? mentionText = null,
        int excerptChars = 420,
        int mentionedExcerptChars = 8_000,
        bool includeWeak = false)
    {
        ArgumentNullException.ThrowIfNull(library);
        EnsureCurrent(library);
        GeometricMemoryIndex index = Load();
        return QuerySnapshot(
            library,
            index,
            queryText,
            maxCharacters,
            topK,
            excludeNodeIds,
            excludeProjectIds,
            mentionText,
            excerptChars,
            mentionedExcerptChars,
            includeWeak: includeWeak);
    }

    public Task<GeometricMemoryQueryResult> QueryAsync(
        LibraryStore library,
        string queryText,
        int maxCharacters,
        int topK = DefaultTopK,
        IReadOnlyCollection<string>? excludeNodeIds = null,
        IReadOnlyCollection<string>? excludeProjectIds = null,
        string? mentionText = null,
        int excerptChars = 420,
        int mentionedExcerptChars = 8_000,
        CancellationToken cancellationToken = default,
        bool includeWeak = false) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Query(
                    library,
                    queryText,
                    maxCharacters,
                    topK,
                    excludeNodeIds,
                    excludeProjectIds,
                    mentionText,
                    excerptChars,
                    mentionedExcerptChars,
                    includeWeak);
            },
            cancellationToken);

    internal static bool TitleMentioned(
        GeometricMemoryNode node,
        string? mentionText,
        IReadOnlyDictionary<string, double>? idf)
    {
        if (node is null || string.IsNullOrWhiteSpace(mentionText) || string.IsNullOrWhiteSpace(node.Title))
        {
            return false;
        }

        if (node.Title.Length >= 6 &&
            GeometricMemoryMath.ContainsWholePhrase(mentionText, node.Title))
        {
            return true;
        }

        foreach (string term in GeometricMemoryMath.MemoryTitleTerms(node.Title))
        {
            if (term.Length < 5)
            {
                continue;
            }

            double termIdf = 1.0;
            if (idf is not null && idf.TryGetValue(term, out double value))
            {
                termIdf = value;
            }

            if (termIdf < GeometricMemoryMath.RareMentionIdf)
            {
                continue;
            }

            if (GeometricMemoryMath.ContainsWholePhrase(mentionText, term))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TitleOrTokenMentioned(GeometricMemoryNode node, string? text) =>
        TitleMentioned(node, text, idf: null);

    private void EnsureCurrentUnlocked(LibraryStore library, CancellationToken cancellationToken)
    {
        HydrateUnlocked();
        var index = _state.Index;
        if (index.SchemaVersion < CurrentSchemaVersion ||
            index.TextVersion != GeometricMemoryMath.MemoryTextVersion ||
            !File.Exists(IndexPath))
        {
            if (File.Exists(IndexPath) && index.SchemaVersion < CurrentSchemaVersion)
            {
                if (!TryMigrateBackupUnlocked(index))
                {
                    return;
                }
            }

            RebuildUnlocked(library, cancellationToken);
            return;
        }

        var scan = ScanLibrary(library, index, cancellationToken);
        _state.Facts = scan.Facts;
        _state.Projects = scan.Projects;
        if (FingerprintsMatch(index, scan) && PassagesCoverNodes(index))
        {
            return;
        }

        if (FingerprintsMatch(index, scan))
        {
            RebuildUnlocked(library, cancellationToken);
            return;
        }

        ApplyIncrementalUnlocked(library, index, scan);
    }

    private void ApplyIncrementalUnlocked(LibraryStore library, GeometricMemoryIndex current, LibraryScan scan)
    {
        var index = CloneIndex(current);
        var keep = new HashSet<string>(scan.Nodes.Keys, StringComparer.OrdinalIgnoreCase);
        index.Nodes.RemoveAll(n => !keep.Contains(n.Id));
        index.Passages.RemoveAll(p => !keep.Contains(p.NodeId));
        foreach (string stale in index.ItemFingerprints.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            index.ItemFingerprints.Remove(stale);
        }

        foreach (var pair in scan.Nodes)
        {
            if (scan.Unchanged.Contains(pair.Key) ||
                (index.ItemFingerprints.TryGetValue(pair.Key, out string? existing) &&
                 string.Equals(existing, pair.Value.Fingerprint, StringComparison.Ordinal) &&
                 index.Nodes.Any(n => string.Equals(n.Id, pair.Key, StringComparison.OrdinalIgnoreCase))))
            {
                index.ItemFingerprints[pair.Key] = pair.Value.Fingerprint;
                if (!index.Passages.Any(p => string.Equals(p.NodeId, pair.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    string markdown = pair.Value.Markdown;
                    if (string.IsNullOrEmpty(markdown))
                    {
                        try
                        {
                            markdown = library.ReadItemMarkdown(pair.Value.Project.Id, pair.Value.Item.Id);
                        }
                        catch
                        {
                            markdown = string.Empty;
                        }
                    }

                    UpsertPassages(index, pair.Key, markdown);
                }

                continue;
            }

            UpsertNode(index, pair.Value.Project, pair.Value.Item, pair.Value.Markdown, pair.Value.Hash);
            UpsertPassages(index, pair.Key, pair.Value.Markdown);
            index.ItemFingerprints[pair.Key] = pair.Value.Fingerprint;
        }

        index.Skipped = scan.Skipped;
        RecomputeGeometry(index);
        SaveUnlocked(index);
    }

    private void RebuildUnlocked(LibraryStore library, CancellationToken cancellationToken)
    {
        var scan = ScanLibrary(library, current: null, cancellationToken);
        _state.Facts = scan.Facts;
        _state.Projects = scan.Projects;
        SaveUnlocked(BuildFromScan(scan, cancellationToken));
    }

    /// <summary>A fresh index of the library that is not saved and not shared.</summary>
    internal static GeometricMemoryIndex BuildSnapshot(LibraryStore library, CancellationToken cancellationToken = default) =>
        BuildFromScan(ScanLibrary(library, current: null, cancellationToken), cancellationToken);

    private static GeometricMemoryIndex BuildFromScan(LibraryScan scan, CancellationToken cancellationToken)
    {
        var index = new GeometricMemoryIndex
        {
            SchemaVersion = CurrentSchemaVersion,
            TextVersion = GeometricMemoryMath.MemoryTextVersion,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Skipped = scan.Skipped,
        };

        foreach (var pair in scan.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpsertNode(index, pair.Value.Project, pair.Value.Item, pair.Value.Markdown, pair.Value.Hash);
            UpsertPassages(index, pair.Key, pair.Value.Markdown);
            index.ItemFingerprints[pair.Key] = pair.Value.Fingerprint;
        }

        RecomputeGeometry(index);
        return index;
    }

    /// <summary>A copy of the index as it would be without these items.</summary>
    internal static GeometricMemoryIndex Without(GeometricMemoryIndex index, IReadOnlySet<string> nodeIds)
    {
        var copy = CloneIndex(index);
        copy.Nodes.RemoveAll(n => nodeIds.Contains(n.Id));
        copy.Passages.RemoveAll(p => nodeIds.Contains(p.NodeId));
        RecomputeGeometry(copy);
        return copy;
    }

    /// <summary>Searches an index that is not the saved one. Returns node ids, best first.</summary>
    internal Func<string, int, IReadOnlyList<string>> OpenSnapshot(LibraryStore library, GeometricMemoryIndex index)
    {
        var postings = BuildPostings(index);
        return (text, topK) => QuerySnapshot(
                library, index, text, 4_000, topK, null, null, null, 180, 180, postings, withExcerpts: false, includeWeak: true)
            .Hits.Select(h => h.Node.Id).ToList();
    }

    /// <summary>A file that was edited outside Folio has another text than Folio saved; its file time is then the change.</summary>
    private static void NoteOutsideEdit(LibraryScan scan, LibraryItem item, string hash, long ticks)
    {
        if (ticks > 0 &&
            !string.IsNullOrWhiteSpace(item.ContentHash) &&
            !string.Equals(item.ContentHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            scan.Facts[item.Id] = scan.Facts[item.Id] with
            {
                Changed = new DateTimeOffset(ticks, TimeSpan.Zero),
            };
        }
    }

    private static LibraryScan ScanLibrary(
        LibraryStore library,
        GeometricMemoryIndex? current,
        CancellationToken cancellationToken)
    {
        var scan = new LibraryScan { Projects = library.ListProjects() };
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in scan.Projects)
        {
            foreach (var item in project.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string nodeId = GeometricMemoryMath.NodeId(project.Id, item.Id);
                if (!item.IsLink && !item.IsCompanionCopy)
                {
                    scan.Facts[item.Id] = new GeometricMemoryItemFacts(
                        nodeId, item.Title, item.CreatedUtc, item.ChangedUtc, item.ReplacedByItemId, item.Publication);
                }

                if (item.IsLink || item.IsCompanionCopy || item.HiddenFromMemory)
                {
                    continue;
                }

                bool stamped = library.TryGetItemFileStamp(project.Id, item.Id, out long ticks, out long length);
                if (stamped &&
                    current is not null &&
                    current.ItemFingerprints.TryGetValue(nodeId, out string? existingFingerprint) &&
                    TryReadStamp(existingFingerprint, out long oldTicks, out long oldLength) &&
                    oldTicks == ticks &&
                    oldLength == length &&
                    existingFingerprint.Contains("|" + item.Title + "|", StringComparison.Ordinal))
                {
                    NoteOutsideEdit(scan, item, existingFingerprint.Split('|')[1], ticks);
                    string hash = item.ContentHash ?? existingFingerprint.Split('|')[1];
                    if (!seenHashes.Add(hash))
                    {
                        continue;
                    }

                    scan.Nodes[nodeId] = new ScannedItem(
                        project,
                        item,
                        Markdown: string.Empty,
                        hash,
                        existingFingerprint);
                    scan.Unchanged.Add(nodeId);
                    continue;
                }

                string markdown;
                try
                {
                    markdown = library.ReadItemMarkdown(project.Id, item.Id);
                }
                catch (Exception ex)
                {
                    scan.Skipped.Add(new GeometricMemorySkippedItem
                    {
                        ProjectId = project.Id,
                        ItemId = item.Id,
                        Title = item.Title,
                        Reason = string.IsNullOrWhiteSpace(ex.Message) ? "unreadable" : ex.Message,
                        Fingerprint = Fingerprint(project, item, item.ContentHash ?? "unreadable", ticks, length),
                    });
                    continue;
                }

                string contentHash = LibraryContentIdentity.Hash(markdown);
                NoteOutsideEdit(scan, item, contentHash, ticks);
                if (!seenHashes.Add(contentHash))
                {
                    continue;
                }

                scan.Nodes[nodeId] = new ScannedItem(
                    project,
                    item,
                    markdown,
                    contentHash,
                    Fingerprint(project, item, contentHash, ticks, length));
            }
        }

        return scan;
    }

    private static bool TryReadStamp(string fingerprint, out long ticks, out long length)
    {
        ticks = 0;
        length = 0;
        string[] parts = fingerprint.Split('|');
        return parts.Length >= 7 &&
               long.TryParse(parts[^2], out ticks) &&
               long.TryParse(parts[^1], out length);
    }

    private static bool FingerprintsMatch(GeometricMemoryIndex index, LibraryScan scan)
    {
        if (index.ItemFingerprints.Count != scan.Nodes.Count)
        {
            return false;
        }

        foreach (var pair in scan.Nodes)
        {
            if (!index.ItemFingerprints.TryGetValue(pair.Key, out string? fingerprint) ||
                !string.Equals(fingerprint, pair.Value.Fingerprint, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (index.Skipped.Count != scan.Skipped.Count)
        {
            return false;
        }

        var skipped = index.Skipped
            .Select(s => s.ProjectId + "/" + s.ItemId + "|" + s.Fingerprint)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in scan.Skipped)
        {
            if (!skipped.Contains(item.ProjectId + "/" + item.ItemId + "|" + item.Fingerprint))
            {
                return false;
            }
        }

        return index.Nodes.Count == scan.Nodes.Count;
    }

    private static bool PassagesCoverNodes(GeometricMemoryIndex index)
    {
        if (index.Nodes.Count == 0)
        {
            return true;
        }

        var covered = index.Passages
            .Select(p => p.NodeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return index.Nodes.All(n => covered.Contains(n.Id));
    }

    private static void UpsertPassages(GeometricMemoryIndex index, string nodeId, string markdown)
    {
        index.Passages.RemoveAll(p => string.Equals(p.NodeId, nodeId, StringComparison.OrdinalIgnoreCase));
        index.Passages.AddRange(GeometricMemoryPassages.Split(nodeId, markdown));
    }

    private static void UpsertNode(
        GeometricMemoryIndex index,
        LibraryProject project,
        LibraryItem item,
        string markdown,
        string hash)
    {
        string id = GeometricMemoryMath.NodeId(project.Id, item.Id);
        var previous = index.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
        index.Nodes.RemoveAll(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));

        var tf = GeometricMemoryMath.BuildMemoryTermFrequency(markdown, item.Title);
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
            ContentHash = hash,
            CreatedBy = item.CreatedBy,
            DerivedFromItemIds = item.DerivedFromItemIds?.ToList() ?? new List<string>(),
            X = previous?.X ?? 0,
            Y = previous?.Y ?? 0,
            Z = previous?.Z ?? 0,
            ClusterId = previous?.ClusterId,
            ClusterLabel = previous?.ClusterLabel,
        });
    }

    private static void RecomputeGeometry(GeometricMemoryIndex index)
    {
        index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
        foreach (var node in index.Nodes)
        {
            if (node.Tf.Count > GeometricMemoryMath.MaxTermsPerNode)
            {
                node.Tf = GeometricMemoryMath.SelectTopTermsByTfIdf(node.Tf, index.Idf);
            }

            node.Concepts = GeometricMemoryMath.TopConceptsByTfIdf(node.Tf, index.Idf);
        }

        index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
        index.PassageIdf = GeometricMemoryMath.ComputeIdf(index.Passages.Select(p => (IReadOnlyDictionary<string, double>)p.Tf));
        var weighted = index.Nodes.ToDictionary(
            n => n.Id,
            n => GeometricMemoryMath.Weight(n.Tf, index.Idf),
            StringComparer.OrdinalIgnoreCase);
        var postings = BuildPostings(index);

        foreach (var node in index.Nodes)
        {
            var vec = weighted[node.Id];
            var candidates = CandidateIds(node.Tf.Keys, postings);
            node.Neighbors = candidates
                .Where(id => !string.Equals(id, node.Id, StringComparison.OrdinalIgnoreCase))
                .Select(id => new GeometricNeighbor
                {
                    NodeId = id,
                    Similarity = GeometricMemoryMath.Cosine(vec, weighted[id]),
                })
                .Where(n => n.Similarity > 0)
                .OrderByDescending(n => n.Similarity)
                .ThenBy(n => n.NodeId, StringComparer.OrdinalIgnoreCase)
                .Take(NeighborCount)
                .ToList();
        }

        index.NodeCount = index.Nodes.Count;
        index.SchemaVersion = CurrentSchemaVersion;
        index.TextVersion = GeometricMemoryMath.MemoryTextVersion;
        index.UpdatedUtc = DateTimeOffset.UtcNow;
        index.LoadWarning = null;
    }

    private static void RecomputeGeometryIncremental(GeometricMemoryIndex index, string changedNodeId)
    {
        if (index.Nodes.Count <= 2)
        {
            RecomputeGeometry(index);
            return;
        }

        index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
        var changed = index.Nodes.FirstOrDefault(n =>
            string.Equals(n.Id, changedNodeId, StringComparison.OrdinalIgnoreCase));
        if (changed is null)
        {
            RecomputeGeometry(index);
            return;
        }

        changed = CloneNode(changed);
        int changedIndex = index.Nodes.FindIndex(n =>
            string.Equals(n.Id, changedNodeId, StringComparison.OrdinalIgnoreCase));
        if (changedIndex >= 0)
        {
            index.Nodes[changedIndex] = changed;
        }

        if (changed.Tf.Count > GeometricMemoryMath.MaxTermsPerNode)
        {
            changed.Tf = GeometricMemoryMath.SelectTopTermsByTfIdf(changed.Tf, index.Idf);
        }

        changed.Concepts = GeometricMemoryMath.TopConceptsByTfIdf(changed.Tf, index.Idf);
        index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
        index.PassageIdf = GeometricMemoryMath.ComputeIdf(index.Passages.Select(p => (IReadOnlyDictionary<string, double>)p.Tf));

        var weighted = index.Nodes.ToDictionary(
            n => n.Id,
            n => GeometricMemoryMath.Weight(n.Tf, index.Idf),
            StringComparer.OrdinalIgnoreCase);
        var postings = BuildPostings(index);
        var affected = CandidateIds(changed.Tf.Keys, postings);
        affected.Add(changed.Id);

        for (int i = 0; i < index.Nodes.Count; i++)
        {
            var node = index.Nodes[i];
            if (!affected.Contains(node.Id))
            {
                continue;
            }

            node = CloneNode(node);
            index.Nodes[i] = node;
            var vec = weighted[node.Id];
            var candidates = CandidateIds(node.Tf.Keys, postings);
            node.Neighbors = candidates
                .Where(id => !string.Equals(id, node.Id, StringComparison.OrdinalIgnoreCase))
                .Select(id => new GeometricNeighbor
                {
                    NodeId = id,
                    Similarity = GeometricMemoryMath.Cosine(vec, weighted[id]),
                })
                .Where(n => n.Similarity > 0)
                .OrderByDescending(n => n.Similarity)
                .ThenBy(n => n.NodeId, StringComparer.OrdinalIgnoreCase)
                .Take(NeighborCount)
                .ToList();
        }

        index.NodeCount = index.Nodes.Count;
        index.SchemaVersion = CurrentSchemaVersion;
        index.TextVersion = GeometricMemoryMath.MemoryTextVersion;
        index.UpdatedUtc = DateTimeOffset.UtcNow;
        index.LoadWarning = null;
    }

    private GeometricMemoryQueryResult QuerySnapshot(
        LibraryStore library,
        GeometricMemoryIndex index,
        string queryText,
        int maxCharacters,
        int topK,
        IReadOnlyCollection<string>? excludeNodeIds,
        IReadOnlyCollection<string>? excludeProjectIds,
        string? mentionText,
        int excerptChars,
        int mentionedExcerptChars,
        Dictionary<string, List<string>>? snapshotPostings = null,
        bool withExcerpts = true,
        bool includeWeak = false)
    {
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

        var passageIdf = index.PassageIdf.Count > 0 ? index.PassageIdf : index.Idf;
        string focusedQuery = GeometricMemoryPassages.FocusLongQuery(queryText, mentionText, passageIdf);
        var queryTf = GeometricMemoryMath.BuildMemoryTermFrequency(focusedQuery);
        var queryVec = GeometricMemoryMath.Weight(queryTf, index.Idf);
        var passageQueryVec = GeometricMemoryMath.Weight(queryTf, passageIdf);
        var ranking = new GeometricMemoryRanking(queryTf, passageIdf, index.Passages);
        var postings = snapshotPostings ?? _state.Postings ?? BuildPostings(index);
        var candidateIds = CandidateIds(queryTf.Keys, postings);
        foreach (var node in index.Nodes)
        {
            if (TitleMentioned(node, mentionText, index.Idf))
            {
                candidateIds.Add(node.Id);
            }
        }

        var passagesByNode = index.Passages
            .GroupBy(p => p.NodeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var ranked = new List<RankedDocument>();
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in index.Nodes)
        {
            if (!candidateIds.Contains(node.Id))
            {
                continue;
            }

            if (excludeNodes.Contains(node.Id) || excludeProjects.Contains(node.ProjectId))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(node.ContentHash) && !seenHashes.Add(node.ContentHash))
            {
                continue;
            }

            double nodeScore = GeometricMemoryMath.Cosine(
                queryVec,
                GeometricMemoryMath.Weight(node.Tf, index.Idf));
            GeometricMemoryPassage? bestPassage = null;
            double bestPassageScore = 0;
            double secondPassageScore = 0;
            double bestBm25 = 0;
            double bestCombined = 0;
            if (passagesByNode.TryGetValue(node.Id, out var passages))
            {
                foreach (var passage in passages)
                {
                    double passageScore = GeometricMemoryMath.Cosine(
                        passageQueryVec,
                        GeometricMemoryMath.Weight(passage.Tf, passageIdf));
                    double bm25 = ranking.Score(passage);
                    bestBm25 = Math.Max(bestBm25, bm25);
                    double combined = GeometricMemoryRanking.Combine(passageScore, bm25);
                    if (combined > bestCombined)
                    {
                        bestCombined = combined;
                        bestPassage = passage;
                    }

                    if (passageScore > bestPassageScore)
                    {
                        secondPassageScore = bestPassageScore;
                        bestPassageScore = passageScore;
                    }
                    else if (passageScore > secondPassageScore)
                    {
                        secondPassageScore = passageScore;
                    }
                }
            }

            double score = Math.Max(nodeScore, bestPassageScore);
            if (secondPassageScore > 0)
            {
                score = Math.Max(score, Math.Min(1, bestPassageScore + (0.04 * secondPassageScore)));
            }

            score = GeometricMemoryRanking.Combine(score, bestBm25);
            if (TitleMentioned(node, mentionText, index.Idf))
            {
                score = Math.Max(score, 0.42);
            }

            if (score >= GeometricMemoryMath.MinQuerySimilarity)
            {
                ranked.Add(new RankedDocument(node, score, bestPassage, bestPassageScore));
            }
        }

        var facts = _state.Facts;
        ArticlePublication? Publication(GeometricMemoryNode node) => facts.GetValueOrDefault(node.ItemId)?.Publication;
        var ordered = ranked
            .OrderByDescending(x => x.Score)
            .ThenBy(x => GeometricMemoryPassages.IsOriginalSource(x.Node, Publication(x.Node)) ? 0 : 1)
            .ThenBy(x => x.Node.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var twins = new NearDuplicates(library, index.Idf);
        List<RankedDocument> selected;
        if (includeWeak)
        {
            selected = ordered.Take(Math.Max(1, topK)).ToList();
        }
        else
        {
            bool Strong(RankedDocument hit) => GeometricMemorySelection.IsStrong(
                queryTf,
                passageIdf,
                index.Passages.Count,
                term => passagesByNode.TryGetValue(hit.Node.Id, out var own)
                    ? own.Any(p => p.Tf.ContainsKey(term))
                    : hit.Node.Tf.ContainsKey(term));
            selected = GroupNearDuplicates(
                GeometricMemorySelection.DropWeak(
                    ordered,
                    hit => hit.Score,
                    Strong,
                    hit => TitleMentioned(hit.Node, mentionText, index.Idf)),
                twins,
                Publication,
                Math.Max(1, topK));
        }

        PreferSourcesOnCloseScores(selected, Publication);
        AddConnectedNeighbors(
            selected,
            index,
            passagesByNode,
            passageQueryVec,
            passageIdf,
            excludeNodes,
            excludeProjects,
            Math.Max(1, topK),
            includeWeak ? null : twins,
            Publication);
        if (!includeWeak)
        {
            selected = PutCurrentFirst(
                selected,
                index,
                facts,
                passagesByNode,
                passageQueryVec,
                passageIdf,
                node => excludeNodes.Contains(node.Id) || excludeProjects.Contains(node.ProjectId),
                Math.Max(1, topK));
        }

        if (!withExcerpts)
        {
            return new GeometricMemoryQueryResult(
                selected.Select(s => new GeometricMemoryHit(s.Node, s.Score, string.Empty)).ToList(),
                string.Empty,
                string.Empty);
        }

        int excerptBudget = selected.Count <= 1
            ? Math.Max(excerptChars, mentionedExcerptChars)
            : Math.Max(180, Math.Min(excerptChars, maxCharacters / selected.Count));

        var hits = new List<GeometricMemoryHit>();
        foreach (var item in selected)
        {
            bool mentioned = TitleMentioned(item.Node, mentionText, index.Idf);
            int cap = mentioned && selected.Count == 1
                ? mentionedExcerptChars
                : mentioned
                    ? Math.Max(excerptBudget, Math.Min(mentionedExcerptChars, Math.Max(excerptChars, maxCharacters / selected.Count)))
                    : excerptBudget;
            if (selected.Count > 1)
            {
                cap = Math.Min(cap, Math.Max(180, maxCharacters / selected.Count));
            }

            string excerpt = string.Empty;
            string heading = item.Passage?.Heading ?? string.Empty;
            IReadOnlyList<string> shared = Array.Empty<string>();
            try
            {
                string markdownBody = GeometricMemoryPassages.Normalize(
                    library.ReadItemMarkdown(item.Node.ProjectId, item.Node.ItemId));
                string passageText = item.Passage is null
                    ? markdownBody
                    : GeometricMemoryPassages.Slice(markdownBody, item.Passage.Start, item.Passage.Length);
                if (string.IsNullOrWhiteSpace(passageText))
                {
                    passageText = markdownBody;
                }

                if (mentioned && markdownBody.Length <= mentionedExcerptChars && selected.Count == 1)
                {
                    excerpt = GeometricMemoryMath.MakeExcerpt(markdownBody, mentionedExcerptChars);
                }
                else
                {
                    excerpt = GeometricMemoryMath.MakeExcerpt(passageText, cap);
                }

                if (item.Passage is not null)
                {
                    shared = GeometricMemoryPassages.SharedTerms(queryTf, item.Passage.Tf, passageIdf);
                }
            }
            catch
            {
                excerpt = item.Node.Blurb;
            }

            hits.Add(new GeometricMemoryHit(
                item.Node,
                item.Score,
                excerpt,
                heading,
                shared,
                GeometricMemoryPassages.OriginLabel(item.Node, Publication(item.Node)),
                item.ConnectedTo is null
                    ? RelatedLabel(item.Node, selected, twins)
                    : "connected to " + item.ConnectedTo + "; not a direct match",
                item.AlsoStoredAs,
                TimeNotes(
                    item.Node,
                    selected,
                    index,
                    facts,
                    twins,
                    node => excludeNodes.Contains(node.Id) || excludeProjects.Contains(node.ProjectId)),
                SourcesOf(library, item.Node),
                Publication(item.Node)));
        }

        string markdown = FormatHitsMarkdown(hits, maxCharacters);
        string summary = hits.Count == 0
            ? "Geometric memory: no close neighbors."
            : $"Geometric memory: {hits.Count} neighbor(s).";
        if (index.Skipped.Count > 0)
        {
            summary += $" {index.Skipped.Count} item(s) skipped.";
        }

        return new GeometricMemoryQueryResult(hits, markdown, summary);
    }

    private static void AddConnectedNeighbors(
        List<RankedDocument> selected,
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, List<GeometricMemoryPassage>> passagesByNode,
        IReadOnlyDictionary<string, double> passageQueryVec,
        IReadOnlyDictionary<string, double> passageIdf,
        HashSet<string> excludeNodes,
        HashSet<string> excludeProjects,
        int topK,
        NearDuplicates? twins,
        Func<GeometricMemoryNode, ArticlePublication?> publication)
    {
        if (selected.Count == 0 || selected.Count >= topK)
        {
            return;
        }

        var selectedIds = selected
            .Select(s => s.Node.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        selectedIds.UnionWith(selected.SelectMany(s => s.AlsoStoredAs).Select(n => n.Id));
        double closest = twins is null
            ? GeometricMemoryMath.MinQuerySimilarity
            : GeometricMemorySelection.MinConnectedSimilarity;
        var seenHashes = selected
            .Select(s => s.Node.ContentHash)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodesById = index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var seed in selected.Take(3).ToList())
        {
            foreach (var neighbor in seed.Node.Neighbors.OrderByDescending(n => n.Similarity))
            {
                if (selected.Count >= topK)
                {
                    return;
                }

                if (neighbor.Similarity < closest ||
                    selectedIds.Contains(neighbor.NodeId) ||
                    !nodesById.TryGetValue(neighbor.NodeId, out var node))
                {
                    continue;
                }

                if (excludeNodes.Contains(node.Id) || excludeProjects.Contains(node.ProjectId))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(node.ContentHash) && !seenHashes.Add(node.ContentHash))
                {
                    continue;
                }

                if (twins is not null && selected.Any(s => PublishedPosts.AreTranslations(publication(s.Node), publication(node))))
                {
                    continue;
                }

                int twin = twins is null ? -1 : selected.FindIndex(s => twins.Same(s.Node, node));
                if (twin >= 0)
                {
                    selected[twin] = selected[twin] with { AlsoStoredAs = [.. selected[twin].AlsoStoredAs, node] };
                    selectedIds.Add(node.Id);
                    continue;
                }

                var (bestPassage, bestPassageScore) = BestPassage(node.Id, passagesByNode, passageQueryVec, passageIdf);
                selected.Add(new RankedDocument(
                    node,
                    neighbor.Similarity,
                    bestPassage,
                    bestPassageScore,
                    seed.Node.Title));
                selectedIds.Add(node.Id);
            }
        }
    }

    private static (GeometricMemoryPassage? Passage, double Score) BestPassage(
        string nodeId,
        IReadOnlyDictionary<string, List<GeometricMemoryPassage>> passagesByNode,
        IReadOnlyDictionary<string, double> passageQueryVec,
        IReadOnlyDictionary<string, double> passageIdf)
    {
        GeometricMemoryPassage? best = null;
        double bestScore = 0;
        if (passagesByNode.TryGetValue(nodeId, out var passages))
        {
            foreach (var passage in passages)
            {
                double score = GeometricMemoryMath.Cosine(
                    passageQueryVec,
                    GeometricMemoryMath.Weight(passage.Tf, passageIdf));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = passage;
                }
            }
        }

        return (best, bestScore);
    }

    /// <summary>
    /// Puts the current item before the one it replaces, and adds it when only the old one matched. This
    /// happens only where the user marked it: age alone never moves a hit.
    /// </summary>
    private static List<RankedDocument> PutCurrentFirst(
        List<RankedDocument> selected,
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, GeometricMemoryItemFacts> facts,
        IReadOnlyDictionary<string, List<GeometricMemoryPassage>> passagesByNode,
        IReadOnlyDictionary<string, double> passageQueryVec,
        IReadOnlyDictionary<string, double> passageIdf,
        Func<GeometricMemoryNode, bool> excluded,
        int topK)
    {
        var result = selected.ToList();
        foreach (var old in selected)
        {
            if (GeometricMemoryTime.CurrentFor(facts, old.Node.ItemId) is not { } current ||
                index.Nodes.FirstOrDefault(n => string.Equals(n.Id, current.Facts.NodeId, StringComparison.OrdinalIgnoreCase)) is not { } node ||
                excluded(node))
            {
                continue;
            }

            bool Is(GeometricMemoryNode other) => string.Equals(other.Id, node.Id, StringComparison.OrdinalIgnoreCase);
            int at = result.FindIndex(r => string.Equals(r.Node.Id, old.Node.Id, StringComparison.OrdinalIgnoreCase));
            int found = result.FindIndex(r => Is(r.Node) || r.AlsoStoredAs.Any(Is));
            if (found >= 0 && found < at)
            {
                continue;
            }

            if (found > at)
            {
                var move = result[found];
                result.RemoveAt(found);
                result.Insert(at, move);
                continue;
            }

            var (passage, score) = BestPassage(node.Id, passagesByNode, passageQueryVec, passageIdf);
            var newer = new RankedDocument(node, old.Score, passage, score);
            if (found == at)
            {
                // Both are in one group of near-duplicates: the current one stands for it.
                result[at] = newer with
                {
                    AlsoStoredAs = [.. result[at].AlsoStoredAs.Where(n => !Is(n)), old.Node],
                };
            }
            else
            {
                result.Insert(at, newer);
            }
        }

        return result.Take(topK).ToList();
    }

    /// <summary>What a reader must know about time: the dates, a replacement mark, and a newer hit on the subject.</summary>
    private static IReadOnlyList<string> TimeNotes(
        GeometricMemoryNode node,
        IReadOnlyList<RankedDocument> selected,
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, GeometricMemoryItemFacts> facts,
        NearDuplicates twins,
        Func<GeometricMemoryNode, bool> excluded)
    {
        if (!facts.TryGetValue(node.ItemId, out var own))
        {
            return [];
        }

        var notes = new List<string> { "Date: " + GeometricMemoryTime.Label(own) };
        if (GeometricMemoryTime.CurrentFor(facts, node.ItemId) is { } current)
        {
            var newer = index.Nodes.FirstOrDefault(n =>
                string.Equals(n.Id, current.Facts.NodeId, StringComparison.OrdinalIgnoreCase));

            // Do not name an item that this session may not see.
            notes.Add(newer is null || excluded(newer)
                ? "Replaced: the user marked this as replaced by a newer item that is not shown here."
                : $"Replaced: the user marked this as replaced by \"{newer.Title}\" ({GeometricMemoryTime.Label(current.Facts)}).");
            return notes;
        }

        var later = selected
            .Where(s => !string.Equals(s.Node.Id, node.Id, StringComparison.OrdinalIgnoreCase) &&
                        !node.DerivedFromItemIds.Contains(s.Node.ItemId, StringComparer.OrdinalIgnoreCase) &&
                        !s.Node.DerivedFromItemIds.Contains(node.ItemId, StringComparer.OrdinalIgnoreCase))
            .Select(s => (s.Node, Facts: facts.GetValueOrDefault(s.Node.ItemId)))
            .Where(s => s.Facts is not null &&
                        s.Facts.Latest - own.Latest >= GeometricMemoryTime.MinDifference &&
                        GeometricMemoryTime.CurrentFor(facts, s.Node.ItemId) is null &&
                        twins.Likeness(node, s.Node) >= GeometricMemoryTime.SameSubject)
            .OrderByDescending(s => s.Facts!.Latest)
            .FirstOrDefault();
        if (later.Node is not null)
        {
            notes.Add($"Age: \"{later.Node.Title}\" is about the same subject and is newer ({GeometricMemoryTime.Label(later.Facts!)}).");
        }

        return notes;
    }

    /// <summary>
    /// Near-duplicates share one place. The original source represents them; the others are named with it.
    /// </summary>
    private static List<RankedDocument> GroupNearDuplicates(
        IReadOnlyList<RankedDocument> ordered,
        NearDuplicates twins,
        Func<GeometricMemoryNode, ArticlePublication?> publication,
        int topK)
    {
        var groups = new List<RankedDocument>();
        foreach (var hit in ordered)
        {
            // Another language version of a post says the same. The one that fits the question best stands for both.
            if (groups.Any(g => PublishedPosts.AreTranslations(publication(g.Node), publication(hit.Node))))
            {
                continue;
            }

            int at = groups.FindIndex(g => twins.Same(g.Node, hit.Node));
            if (at < 0)
            {
                if (groups.Count < topK)
                {
                    groups.Add(hit);
                }

                continue;
            }

            var group = groups[at];
            bool takeOver = !GeometricMemoryPassages.IsOriginalSource(group.Node, publication(group.Node)) &&
                            GeometricMemoryPassages.IsOriginalSource(hit.Node, publication(hit.Node));
            groups[at] = takeOver
                ? hit with { Score = group.Score, AlsoStoredAs = [.. group.AlsoStoredAs, group.Node] }
                : group with { AlsoStoredAs = [.. group.AlsoStoredAs, hit.Node] };
        }

        return groups;
    }

    private static void PreferSourcesOnCloseScores(
        List<RankedDocument> selected, Func<GeometricMemoryNode, ArticlePublication?> publication)
    {
        for (int i = 0; i < selected.Count; i++)
        {
            for (int j = i + 1; j < selected.Count; j++)
            {
                if (Math.Abs(selected[i].Score - selected[j].Score) > 0.03)
                {
                    continue;
                }

                bool iSource = GeometricMemoryPassages.IsOriginalSource(selected[i].Node, publication(selected[i].Node));
                bool jSource = GeometricMemoryPassages.IsOriginalSource(selected[j].Node, publication(selected[j].Node));
                if (!iSource && jSource)
                {
                    (selected[i], selected[j]) = (selected[j], selected[i]);
                }
            }
        }
    }

    private static string? RelatedLabel(
        GeometricMemoryNode node,
        IReadOnlyList<RankedDocument> selected,
        NearDuplicates twins)
    {
        foreach (var other in selected)
        {
            if (string.Equals(other.Node.Id, node.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (node.DerivedFromItemIds.Any(id =>
                    string.Equals(id, other.Node.ItemId, StringComparison.OrdinalIgnoreCase)))
            {
                return "derived from " + other.Node.Title + "; not an independent source";
            }

            if (other.Node.DerivedFromItemIds.Any(id =>
                    string.Equals(id, node.ItemId, StringComparison.OrdinalIgnoreCase)))
            {
                return "source for " + other.Node.Title;
            }

            if (twins.Compare(node, other.Node) is { } differences)
            {
                return differences.Count == 0
                    ? "near-duplicate of " + other.Node.Title
                    : $"almost the same as {other.Node.Title}, but they differ in " +
                      string.Join(", ", differences.Take(4).Select(d => "\"" + d + "\"")) +
                      "; one may be out of date";
            }
        }

        return null;
    }

    private void HydrateIfNeeded()
    {
        if (_state.Hydrated)
        {
            return;
        }

        lock (_gate)
        {
            HydrateUnlocked();
        }
    }

    private void HydrateUnlocked()
    {
        if (_state.Hydrated)
        {
            return;
        }

        _state.Index = LoadFromDiskUnlocked();
        _state.Hydrated = true;
        _state.Postings = BuildPostings(_state.Index);
    }

    private GeometricMemoryIndex LoadFromDiskUnlocked()
    {
        if (TryReadIndex(IndexPath, out var index, out string? error))
        {
            _state.LoadWarning = null;
            index.LoadWarning = null;
            return index;
        }

        if (TryReadIndex(BackupIndexPath, out var backup, out _))
        {
            string warning = "memory.json could not be read; loaded memory.json.bak. " + error;
            _state.LoadWarning = warning;
            backup.LoadWarning = warning;
            return backup;
        }

        if (File.Exists(IndexPath) || File.Exists(BackupIndexPath))
        {
            string warning = "Memory index could not be read and will be rebuilt. " + error;
            _state.LoadWarning = warning;
            return new GeometricMemoryIndex { LoadWarning = warning };
        }

        _state.LoadWarning = null;
        return new GeometricMemoryIndex();
    }

    private static bool TryReadIndex(string path, out GeometricMemoryIndex index, out string? error)
    {
        index = new GeometricMemoryIndex();
        error = null;
        try
        {
            if (!File.Exists(path))
            {
                error = "missing";
                return false;
            }

            string json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<GeometricMemoryIndex>(json, JsonOptions);
            if (parsed is null)
            {
                error = "empty";
                return false;
            }

            parsed.Nodes ??= new List<GeometricMemoryNode>();
            parsed.Idf ??= new Dictionary<string, double>(StringComparer.Ordinal);
            parsed.ItemFingerprints ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            parsed.Skipped ??= new List<GeometricMemorySkippedItem>();
            index = parsed;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void SaveUnlocked(GeometricMemoryIndex index)
    {
        Directory.CreateDirectory(MemoryDirectory);
        string tmp = IndexPath + ".tmp";
        string json = JsonSerializer.Serialize(index, JsonOptions);
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(json);
            writer.Flush();
            stream.Flush();
        }

        if (File.Exists(IndexPath))
        {
            File.Copy(IndexPath, BackupIndexPath, overwrite: true);
        }

        File.Copy(tmp, IndexPath, overwrite: true);
        File.Delete(tmp);
        WriteBrief(index);
        _state.Index = index;
        _state.Hydrated = true;
        _state.LoadWarning = index.LoadWarning;
        _state.Postings = BuildPostings(index);
    }

    /// <summary>Writes the brief again, for when a project became private or shared and no text changed.</summary>
    public void RefreshBrief()
    {
        lock (_gate)
        {
            if (!File.Exists(IndexPath))
            {
                return;
            }

            HydrateUnlocked();
            WriteBrief(_state.Index);
        }
    }

    /// <summary>
    /// The brief tells any agent to read it first, so it names shared projects only. A project whose
    /// setting cannot be read is left out too.
    /// </summary>
    private void WriteBrief(GeometricMemoryIndex index)
    {
        var library = new LibraryStore(_libraryRoot);
        var shared = index.Nodes.Select(n => n.ProjectId)
            .Concat(index.Skipped.Select(s => s.ProjectId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(library.IsShared)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        File.WriteAllText(BriefPath, FormatBrief(index, shared));
    }

    private bool TryMigrateBackupUnlocked(GeometricMemoryIndex index)
    {
        if (index.SchemaVersion >= CurrentSchemaVersion || !File.Exists(IndexPath))
        {
            return true;
        }

        try
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'");
            string backupRoot = Path.Combine(_libraryRoot, "backups", stamp + "-pre-memory-v2");
            Directory.CreateDirectory(backupRoot);

            if (Directory.Exists(MemoryDirectory))
            {
                CopyDirectory(MemoryDirectory, Path.Combine(backupRoot, "memory"));
            }

            string libraryJson = Path.Combine(_libraryRoot, LibraryStore.RecordsFolderName, "library.json");
            if (File.Exists(libraryJson))
            {
                File.Copy(libraryJson, Path.Combine(backupRoot, "library.json"), overwrite: true);
            }

            string projects = Path.Combine(_libraryRoot, LibraryStore.RecordsFolderName, "projects");
            if (Directory.Exists(projects))
            {
                foreach (string projectDir in Directory.GetDirectories(projects))
                {
                    string projectJson = Path.Combine(projectDir, "project.json");
                    if (!File.Exists(projectJson))
                    {
                        continue;
                    }

                    string destDir = Path.Combine(backupRoot, "projects", Path.GetFileName(projectDir));
                    Directory.CreateDirectory(destDir);
                    File.Copy(projectJson, Path.Combine(destDir, "project.json"), overwrite: true);
                }
            }

            return Directory.Exists(backupRoot);
        }
        catch
        {
            return false;
        }
    }

    private static GeometricMemoryIndex CloneIndex(GeometricMemoryIndex index, bool deep = true)
    {
        var clone = new GeometricMemoryIndex
        {
            SchemaVersion = index.SchemaVersion,
            TextVersion = index.TextVersion,
            UpdatedUtc = index.UpdatedUtc,
            NodeCount = index.NodeCount,
            LoadWarning = index.LoadWarning,
            LayoutVersion = index.LayoutVersion,
            Idf = new Dictionary<string, double>(index.Idf, StringComparer.Ordinal),
            ItemFingerprints = new Dictionary<string, string>(index.ItemFingerprints, StringComparer.OrdinalIgnoreCase),
            Edges = index.Edges.Select(e => new GeometricMemoryEdge
            {
                FromId = e.FromId,
                ToId = e.ToId,
                Kind = e.Kind,
                Score = e.Score,
                SharedTerms = e.SharedTerms.ToList(),
            }).ToList(),
            Skipped = index.Skipped.Select(s => new GeometricMemorySkippedItem
            {
                ProjectId = s.ProjectId,
                ItemId = s.ItemId,
                Title = s.Title,
                Reason = s.Reason,
                Fingerprint = s.Fingerprint,
            }).ToList(),
            Passages = index.Passages.Select(ClonePassage).ToList(),
            PassageIdf = new Dictionary<string, double>(index.PassageIdf, StringComparer.Ordinal),
        };

        foreach (var node in index.Nodes)
        {
            clone.Nodes.Add(deep ? CloneNode(node) : node);
        }

        return clone;
    }

    private static GeometricMemoryNode CloneNode(GeometricMemoryNode node) =>
        new()
        {
            Id = node.Id,
            ProjectId = node.ProjectId,
            ProjectName = node.ProjectName,
            ItemId = node.ItemId,
            Title = node.Title,
            Kind = node.Kind,
            Blurb = node.Blurb,
            Concepts = node.Concepts.ToList(),
            Tf = new Dictionary<string, double>(node.Tf, StringComparer.Ordinal),
            X = node.X,
            Y = node.Y,
            Z = node.Z,
            ClusterId = node.ClusterId,
            ClusterLabel = node.ClusterLabel,
            ContentHash = node.ContentHash,
            CreatedBy = node.CreatedBy,
            DerivedFromItemIds = node.DerivedFromItemIds.ToList(),
            Neighbors = node.Neighbors.Select(n => new GeometricNeighbor
            {
                NodeId = n.NodeId,
                Similarity = n.Similarity,
            }).ToList(),
        };

    private static GeometricMemoryPassage ClonePassage(GeometricMemoryPassage passage) =>
        new()
        {
            Id = passage.Id,
            NodeId = passage.NodeId,
            Heading = passage.Heading,
            Start = passage.Start,
            Length = passage.Length,
            TermTotal = passage.TermTotal,
            Tf = new Dictionary<string, double>(passage.Tf, StringComparer.Ordinal),
        };

    private static Dictionary<string, List<string>> BuildPostings(GeometricMemoryIndex index)
    {
        var postings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var node in index.Nodes)
        {
            foreach (string term in node.Tf.Keys)
            {
                AddPosting(postings, term, node.Id);
            }
        }

        foreach (var passage in index.Passages)
        {
            foreach (string term in passage.Tf.Keys)
            {
                AddPosting(postings, term, passage.NodeId);
            }
        }

        return postings;
    }

    private static void AddPosting(Dictionary<string, List<string>> postings, string term, string nodeId)
    {
        if (!postings.TryGetValue(term, out var list))
        {
            list = new List<string>();
            postings[term] = list;
        }

        if (!list.Contains(nodeId, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(nodeId);
        }
    }

    private static HashSet<string> CandidateIds(
        IEnumerable<string> terms,
        IReadOnlyDictionary<string, List<string>> postings)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string term in terms)
        {
            if (!postings.TryGetValue(term, out var list))
            {
                continue;
            }

            foreach (string id in list)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    internal static string Fingerprint(
        LibraryProject project,
        LibraryItem item,
        string hash,
        long writeTicks = 0,
        long length = 0) =>
        $"{item.Id}|{hash}|{item.Title}|{project.Id}|{(item.HiddenFromMemory ? 1 : 0)}|{writeTicks}|{length}";

    private void libraryStamp(string projectId, string itemId, out long ticks, out long length)
    {
        ticks = 0;
        length = 0;
        try
        {
            string path = new LibraryStore(_libraryRoot).GetItemTextPath(projectId, itemId);
            var info = new FileInfo(path);
            if (info.Exists)
            {
                ticks = info.LastWriteTimeUtc.Ticks;
                length = info.Length;
            }
        }
        catch
        {
            // Stamp is best-effort; a later scan will read the file.
        }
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
        if (hits.Any(h => h.TimeNotes is { Count: > 0 }))
        {
            sb.AppendLine(GeometricMemoryTime.PromptNote);
        }

        if (hits.Any(h => h.Publication is not null))
        {
            sb.AppendLine(PublishedPosts.PromptNote);
        }

        sb.AppendLine();

        int perHit = hits.Count <= 1
            ? maxCharacters
            : Math.Max(160, maxCharacters / hits.Count);

        foreach (var hit in hits)
        {
            var section = new StringBuilder();
            section.AppendLine(
                $"### {hit.Node.Title} ({hit.Node.Kind}) · {hit.Node.ProjectName}");
            section.AppendLine(
                $"- Memory id: `{hit.Node.Id}`");

            // Near the top, because a long section is cut off at the end.
            if (hit.Publication is { } publication)
            {
                section.AppendLine("- " + PublishedPosts.Line(publication));
            }

            foreach (string note in hit.TimeNotes ?? [])
            {
                section.AppendLine("- " + note);
            }

            if (hit.Sources?.PromptNote is { } sourceNote)
            {
                section.AppendLine("- " + sourceNote);
            }

            section.AppendLine(
                $"- Similarity: {hit.Similarity:0.000}");
            if (hit.Node.Concepts.Count > 0)
            {
                section.AppendLine($"- Concepts: {string.Join(", ", hit.Node.Concepts)}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Node.Blurb))
            {
                section.AppendLine($"- Blurb: {hit.Node.Blurb}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Heading))
            {
                section.AppendLine($"- Heading: {hit.Heading}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Origin))
            {
                section.AppendLine($"- Origin: {hit.Origin}");
            }

            if (hit.SharedTerms is { Count: > 0 })
            {
                section.AppendLine($"- Shared terms: {string.Join(", ", hit.SharedTerms)}");
            }

            if (!string.IsNullOrWhiteSpace(hit.RelatedTo))
            {
                section.AppendLine($"- Related: {hit.RelatedTo}");
            }

            if (hit.AlsoStoredAs is { Count: > 0 })
            {
                section.AppendLine($"- Also stored, almost the same text: {string.Join("; ", hit.AlsoStoredAs.Select(n => n.Title))}");
            }

            if (!string.IsNullOrWhiteSpace(hit.Excerpt))
            {
                section.AppendLine();
                section.AppendLine(hit.Excerpt.Trim());
            }

            section.AppendLine();
            string chunk = section.ToString();
            if (chunk.Length > perHit && hits.Count > 1)
            {
                chunk = chunk[..Math.Max(80, perHit - 16)].TrimEnd() + "\n…\n";
            }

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

    private static string FormatBrief(GeometricMemoryIndex index, IReadOnlySet<string> sharedProjectIds)
    {
        var nodes = index.Nodes.Where(n => sharedProjectIds.Contains(n.ProjectId)).ToList();
        int skipped = index.Skipped.Count(s => sharedProjectIds.Contains(s.ProjectId));
        var sb = new StringBuilder();
        sb.AppendLine("# Folio geometric memory");
        sb.AppendLine();
        sb.AppendLine("Common cross-project memory. Read this brief first; open library files by project/item id only when needed.");
        sb.AppendLine("Also read ../guidance/FOLIO.md, RULES.md, and MORAL.md before research or red-team.");
        sb.AppendLine();
        sb.AppendLine($"- Nodes: {nodes.Count}");
        sb.AppendLine($"- Updated: {index.UpdatedUtc:yyyy-MM-dd HH:mm}Z");
        if (skipped > 0)
        {
            sb.AppendLine($"- Skipped: {skipped}");
        }

        sb.AppendLine();
        sb.AppendLine("## Map");
        sb.AppendLine();

        foreach (var node in nodes.OrderBy(n => n.ProjectName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase))
        {
            string concepts = node.Concepts.Count > 0 ? $" — {string.Join(", ", node.Concepts)}" : string.Empty;
            sb.AppendLine(
                $"- `{node.Id}` {node.Title} ({node.Kind}) · {node.ProjectName}{concepts}");
        }

        return sb.ToString();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string dir in Directory.GetDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
        }
    }

    private static string NormalizeRoot(string libraryRoot)
    {
        try
        {
            return Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return libraryRoot;
        }
    }

    private sealed record RankedDocument(
        GeometricMemoryNode Node,
        double Score,
        GeometricMemoryPassage? Passage,
        double PassageScore,
        string? ConnectedTo = null)
    {
        public IReadOnlyList<GeometricMemoryNode> AlsoStoredAs { get; init; } = [];
    }

    /// <summary>
    /// Compares texts during one query. Word matching ignores numbers and "not", so those are read from the
    /// text itself: "85 euro" and "110 euro" must stay two hits.
    /// </summary>
    private sealed class NearDuplicates(LibraryStore library, IReadOnlyDictionary<string, double> idf)
    {
        private const double WorthReading = 0.7;
        private readonly Dictionary<string, string?> _bodies = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, double>> _nodeVectors = new(StringComparer.OrdinalIgnoreCase);

        public double Likeness(GeometricMemoryNode a, GeometricMemoryNode b) =>
            GeometricMemoryMath.Cosine(NodeVector(a), NodeVector(b));

        public bool Same(GeometricMemoryNode a, GeometricMemoryNode b) => Compare(a, b) is { Count: 0 };

        /// <summary>Null when the texts are not nearly the same; otherwise the differences that matter.</summary>
        public IReadOnlyList<string>? Compare(GeometricMemoryNode a, GeometricMemoryNode b)
        {
            if (Likeness(a, b) < WorthReading ||
                Body(a) is not { } first ||
                Body(b) is not { } second ||
                GeometricMemoryMath.Cosine(TextVector(first), TextVector(second)) < GeometricMemorySelection.NearDuplicateScore)
            {
                return null;
            }

            return MemoryDreamer.DecisiveDifferences(first, second);
        }

        private Dictionary<string, double> NodeVector(GeometricMemoryNode node)
        {
            if (!_nodeVectors.TryGetValue(node.Id, out var vector))
            {
                _nodeVectors[node.Id] = vector = GeometricMemoryMath.Weight(node.Tf, idf);
            }

            return vector;
        }

        private Dictionary<string, double> TextVector(string body) =>
            GeometricMemoryMath.Weight(GeometricMemoryMath.BuildMemoryTermFrequency(body), idf);

        private string? Body(GeometricMemoryNode node)
        {
            if (!_bodies.TryGetValue(node.Id, out string? body))
            {
                try
                {
                    body = library.ReadItemMarkdown(node.ProjectId, node.ItemId);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    body = null;
                }

                _bodies[node.Id] = body;
            }

            return body;
        }
    }

    private sealed class MemoryRootState
    {
        public GeometricMemoryIndex Index = new();
        public bool Hydrated;
        public string? LoadWarning;
        public Dictionary<string, List<string>>? Postings;

        /// <summary>The projects as they were at the last look at the library.</summary>
        public IReadOnlyList<LibraryProject> Projects = [];

        /// <summary>Dates and replacement marks by item id, from the last look at the library.</summary>
        public IReadOnlyDictionary<string, GeometricMemoryItemFacts> Facts =
            new Dictionary<string, GeometricMemoryItemFacts>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class LibraryScan
    {
        public Dictionary<string, ScannedItem> Nodes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<GeometricMemorySkippedItem> Skipped { get; } = new();
        public HashSet<string> Unchanged { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, GeometricMemoryItemFacts> Facts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public required IReadOnlyList<LibraryProject> Projects { get; init; }
    }

    private sealed record ScannedItem(
        LibraryProject Project,
        LibraryItem Item,
        string Markdown,
        string Hash,
        string Fingerprint);
}
