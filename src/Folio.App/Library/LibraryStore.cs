using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Filesystem-backed library under AppSettings.EffectiveLibraryRoot.
/// Each project may optionally link a user workspace folder (e.g. Documents\Topic).
/// </summary>
public sealed class LibraryStore
{
    /// <summary>How many replaced texts the trash keeps for one item.</summary>
    private const int MaxEarlierVersions = 5;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _root;
    private readonly object _lock;
    private bool _deduplicating;
    private bool _removingCompanions;
    private bool _companionsChecked;

    /// <summary>Library folders already checked for project folders that the list had lost.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Recovered =
        new(StringComparer.OrdinalIgnoreCase);

    public LibraryStore(string? libraryRoot = null)
    {
        _root = string.IsNullOrWhiteSpace(libraryRoot)
            ? AppSettings.EffectiveLibraryRoot(AppSettings.Load().LibraryRootPath)
            : libraryRoot.Trim();
        // Other LibraryStore/GeometricMemoryStore instances may be constructed against this same root
        // concurrently, so the index load-mutate-save sequence needs a lock shared by root, not per-instance.
        _lock = LibraryRootLocks.GetLock(_root);
    }

    public string Root => _root;

    public static LibraryStore FromSettings(AppSettings? settings = null)
    {
        settings ??= AppSettings.Load();
        return new LibraryStore(AppSettings.EffectiveLibraryRoot(settings.LibraryRootPath));
    }

    public void EnsureInitialized()
    {
        lock (_lock)
        {
            Directory.CreateDirectory(ProjectsDirectory);
            if (!File.Exists(IndexPath))
            {
                SaveIndex(RebuildIndexFromFolders());
            }

            if (Recovered.TryAdd(_root, true))
            {
                RecoverLostProjectsUnlocked();
            }
        }

        TrySyncGuidance(() => GlobalGuidanceStore.ForLibrary(this).EnsureDefaults());
        TryDeduplicate();
        if (!_companionsChecked)
        {
            _companionsChecked = true;
            TryRemoveCompanionCopies();
        }
    }

    public IReadOnlyList<LibraryProject> ListProjects()
    {
        EnsureInitialized();
        List<LibraryProject> projects;
        lock (_lock)
        {
            var index = LoadIndex();
            projects = new List<LibraryProject>();
            var changed = false;

            foreach (string id in index.ProjectIds.ToList())
            {
                var project = TryLoadProject(id);
                if (project is null)
                {
                    // A project that cannot be read right now stays in the list. Only a folder that is gone leaves it.
                    if (Directory.Exists(ProjectDirectory(id)))
                    {
                        continue;
                    }

                    index.ProjectIds.Remove(id);
                    changed = true;
                    continue;
                }

                projects.Add(project);
            }

            if (changed)
            {
                SaveIndex(index);
            }
        }

        return projects.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public LibraryProject CreateProject(
        string name,
        string? description = null,
        string? workspaceRootPath = null,
        string? role = null)
    {
        EnsureInitialized();
        string trimmed = string.IsNullOrWhiteSpace(name) ? "Untitled project" : name.Trim();
        var now = DateTimeOffset.UtcNow;
        var project = new LibraryProject
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = trimmed,
            Description = description?.Trim() ?? string.Empty,
            CreatedUtc = now,
            UpdatedUtc = now,
            WorkspaceRootPath = NormalizeWorkspacePath(workspaceRootPath),
            Role = string.IsNullOrWhiteSpace(role) ? null : role.Trim(),
        };

        if (!string.IsNullOrWhiteSpace(project.WorkspaceRootPath))
        {
            Directory.CreateDirectory(project.WorkspaceRootPath);
        }

        SaveProject(project);
        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = now,
            Op = "project-create",
            Note = string.IsNullOrWhiteSpace(project.WorkspaceRootPath)
                ? "created"
                : $"created; workspace={project.WorkspaceRootPath}",
        });
        SyncAgentManifest(project);

        lock (_lock)
        {
            var index = LoadIndex();
            if (!index.ProjectIds.Contains(project.Id, StringComparer.OrdinalIgnoreCase))
            {
                index.ProjectIds.Add(project.Id);
                SaveIndex(index);
            }
        }

        return project;
    }

    /// <summary>
    /// Puts projects back in the list whose folder still exists. Returns how many were found.
    /// </summary>
    public int RecoverLostProjects()
    {
        lock (_lock)
        {
            return RecoverLostProjectsUnlocked();
        }
    }

    private int RecoverLostProjectsUnlocked()
    {
        var index = LoadIndex();
        var known = index.ProjectIds.Select(SanitizeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lost = ProjectIdsOnDisk().Where(id => !known.Contains(SanitizeId(id))).ToList();
        if (lost.Count == 0)
        {
            return 0;
        }

        index.ProjectIds.AddRange(lost);
        SaveIndex(index);
        return lost.Count;
    }

    private List<string> ProjectIdsOnDisk()
    {
        if (!Directory.Exists(ProjectsDirectory))
        {
            return [];
        }

        return Directory.GetDirectories(ProjectsDirectory)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(id => id.Length > 0 && TryLoadProject(id) is not null)
            .ToList();
    }

    private LibraryIndex RebuildIndexFromFolders()
    {
        var ids = ProjectIdsOnDisk();
        return new LibraryIndex { ProjectIds = ids, DedupVersion = ids.Count > 0 ? 1 : 0 };
    }

    /// <summary>Decides whether other sessions, or internet models, may read this project.</summary>
    public void SetProjectSharing(string projectId, ProjectSharing sharing)
    {
        lock (_lock)
        {
            var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
            project.Sharing = sharing;
            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            AppendProvenance(project, new ProvenanceEvent
            {
                Utc = DateTimeOffset.UtcNow,
                Op = "sharing",
                Note = sharing.ToString(),
            });
        }

        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RefreshBrief());
    }

    /// <summary>True when any session may read the project. False when its setting cannot be read.</summary>
    internal bool IsShared(string projectId) =>
        TryLoadProject(projectId) is { Sharing: ProjectSharing.Shared };

    /// <summary>Projects whose text stays out of sessions about something else.</summary>
    public IReadOnlyList<string> ListPrivateProjectIds(string? currentProjectId = null) =>
        ListProjects()
            .Where(p => p.Sharing != ProjectSharing.Shared &&
                        !string.Equals(p.Id, currentProjectId, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Id)
            .ToList();

    /// <summary>
    /// Moves an item to another project and keeps its id, text, images, and links to it.
    /// <paramref name="change"/> can adjust the item in the same save.
    /// </summary>
    public LibraryItem MoveItem(string projectId, string itemId, string targetProjectId, Action<LibraryItem>? change = null)
    {
        lock (_lock)
        {
            var source = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
            var item = source.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Library item not found.");
            if (item.IsLink)
            {
                return MoveItem(item.LinkedProjectId!, item.LinkedItemId!, targetProjectId, change);
            }

            change?.Invoke(item);
            if (string.Equals(projectId, targetProjectId, StringComparison.OrdinalIgnoreCase))
            {
                source.UpdatedUtc = DateTimeOffset.UtcNow;
                SaveProject(source);
                SyncAgentManifest(source);
                return item;
            }

            var target = GetProject(targetProjectId) ?? throw new InvalidOperationException("Project not found.");
            string from = ItemFilePath(source.Id, item.Id);
            string to = ItemFilePath(target.Id, item.Id);
            string text = File.ReadAllText(from);
            string fromImages = Path.Combine(Path.GetDirectoryName(from)!, item.Id + "_images");

            // Copy first and delete last, so a failure halfway leaves two copies and never none.
            AtomicFile.WriteAllText(to, text);
            if (Directory.Exists(fromImages))
            {
                CopyDirectory(fromImages, Path.Combine(Path.GetDirectoryName(to)!, item.Id + "_images"));
            }

            target.Items.RemoveAll(i =>
                i.IsLink && string.Equals(i.LinkedItemId, item.Id, StringComparison.OrdinalIgnoreCase));
            target.Items.Add(item);
            target.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(target);

            foreach (var project in LoadProjectsUnlocked().Where(p => p.Id != target.Id && p.Id != source.Id))
            {
                var links = project.Items.Where(i =>
                    i.IsLink && string.Equals(i.LinkedItemId, item.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (links.Count == 0)
                {
                    continue;
                }

                links.ForEach(link => link.LinkedProjectId = target.Id);
                SaveProject(project);
                SyncAgentManifest(project);
            }

            source.Items.RemoveAll(i => string.Equals(i.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            source.FocusItemIds.RemoveAll(id => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase));
            source.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(source);
            File.Delete(from);
            if (Directory.Exists(fromImages))
            {
                Directory.Delete(fromImages, recursive: true);
            }

            foreach (var project in new[] { source, target })
            {
                AppendProvenance(project, new ProvenanceEvent
                {
                    Utc = DateTimeOffset.UtcNow,
                    Op = "move",
                    ItemId = item.Id,
                    Title = item.Title,
                    Kind = item.Kind,
                    Note = source.Name + " > " + target.Name,
                });
                SyncAgentManifest(project);
            }

            TrySyncMemory(() =>
            {
                var memory = GeometricMemoryStore.ForLibrary(this);
                memory.RemoveItem(source.Id, item.Id);
                if (!item.HiddenFromMemory)
                {
                    memory.IndexItem(target, item, text);
                }
            });
            return item;
        }
    }

    public LibraryProject? GetProject(string projectId)
    {
        EnsureInitialized();
        return TryLoadProject(projectId);
    }

    public void RenameProject(string projectId, string newName)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        project.Name = string.IsNullOrWhiteSpace(newName) ? project.Name : newName.Trim();
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        SyncAgentManifest(project);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RenameProject(project.Id, project.Name));
    }

    public void SetProjectWorkspaceRoot(string projectId, string? workspaceRootPath)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        string? normalized = NormalizeWorkspacePath(workspaceRootPath);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            Directory.CreateDirectory(normalized);
        }

        project.WorkspaceRootPath = normalized;
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow,
            Op = "workspace-link",
            Note = normalized is null ? "cleared" : normalized,
        });
        SyncAgentManifest(project);
    }

    public void UpdateProjectMeta(
        string projectId,
        string? goal = null,
        string? summary = null,
        string? status = null,
        IReadOnlyList<string>? focusItemIds = null)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        if (goal is not null)
        {
            project.Goal = goal.Trim();
        }

        if (summary is not null)
        {
            project.Summary = summary.Trim();
        }

        if (status is not null)
        {
            project.Status = string.IsNullOrWhiteSpace(status) ? ProjectStatus.Active : status.Trim();
        }

        if (focusItemIds is not null)
        {
            project.FocusItemIds = focusItemIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        SyncAgentManifest(project);
    }

    public void DeleteProject(string projectId)
    {
        EnsureInitialized();
        lock (_lock)
        {
            PromoteLinksToProject(projectId);
            string dir = ProjectDirectory(projectId);
            if (Directory.Exists(dir))
            {
                MoveProjectToTrash(projectId, dir);
            }

            var index = LoadIndex();
            index.ProjectIds.RemoveAll(id => string.Equals(id, projectId, StringComparison.OrdinalIgnoreCase));
            SaveIndex(index);
        }

        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RemoveProject(projectId));
    }

    public LibraryItem AddMarkdownItem(
        string projectId,
        string title,
        string markdown,
        LibraryItemKind kind,
        string? sourceHint = null,
        IReadOnlyList<string>? derivedFromItemIds = null,
        string? createdBy = null,
        Folio.App.Ingest.ImportedAssets? assets = null,
        string? audience = null,
        string? pairItemId = null) =>
        AddMarkdownItemDetailed(
            projectId,
            title,
            markdown,
            kind,
            sourceHint,
            derivedFromItemIds,
            createdBy,
            assets,
            audience,
            pairItemId).Item;

    public LibraryAddResult AddMarkdownItemDetailed(
        string projectId,
        string title,
        string markdown,
        LibraryItemKind kind,
        string? sourceHint = null,
        IReadOnlyList<string>? derivedFromItemIds = null,
        string? createdBy = null,
        Folio.App.Ingest.ImportedAssets? assets = null,
        string? audience = null,
        string? pairItemId = null,
        bool keepOwnCopy = false)
    {
        lock (_lock)
        {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        string body = markdown ?? string.Empty;
        bool companion = !string.IsNullOrWhiteSpace(audience);
        if (!companion && !keepOwnCopy)
        {
            var existing = FindSameContent(body);
            if (existing is not null)
            {
                return ReuseOrLink(project, existing.Value.Project, existing.Value.Item, title, kind, sourceHint, createdBy);
            }

            // The same file or page with new text: this project keeps one current version, and the
            // earlier one goes to the trash. Another project keeps the version it already had.
            var sameSource = project.Items.FirstOrDefault(i =>
                !i.IsLink &&
                string.IsNullOrWhiteSpace(i.Audience) &&
                LibraryContentIdentity.HintsMatch(i.SourceHint, sourceHint));
            if (sameSource is not null && assets is null)
            {
                var updated = UpdateMarkdownItem(project.Id, sameSource.Id, sameSource.Title, body);
                return new LibraryAddResult(updated, project.Id, Reused: true, Linked: false, Updated: true);
            }
        }

        var item = new LibraryItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = string.IsNullOrWhiteSpace(title) ? "Untitled" : SanitizeTitle(title.Trim()),
            Kind = kind,
            CreatedUtc = DateTimeOffset.UtcNow,
            SourceHint = string.IsNullOrWhiteSpace(sourceHint) ? null : sourceHint.Trim(),
            DerivedFromItemIds = derivedFromItemIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                ?? new List<string>(),
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? LibraryCreatedBy.User : createdBy.Trim(),
            Blurb = ProjectAgentSync.MakeBlurb(body),
            CharCount = body.Length,
            Audience = string.IsNullOrWhiteSpace(audience) ? null : audience.Trim(),
            PairItemId = string.IsNullOrWhiteSpace(pairItemId) ? null : pairItemId.Trim(),
            ContentHash = LibraryContentIdentity.Hash(body),
        };

        item.SourceHashes = HashSources(item.DerivedFromItemIds);

        string path = ItemFilePath(projectId, item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (assets is not null)
        {
            // Figures from an imported scan live beside the item file so its links keep working.
            try
            {
                string folder = item.Id + "_images";
                assets.CopyTo(Path.Combine(Path.GetDirectoryName(path)!, folder));
                body = assets.Rewrite(body, folder);
                item.Blurb = ProjectAgentSync.MakeBlurb(body);
                item.CharCount = body.Length;
                item.ContentHash = LibraryContentIdentity.Hash(body);
            }
            catch
            {
                // The text is still stored; only the images are missing.
            }
        }

        AtomicFile.WriteAllText(path, body);
        project.Items.Add(item);
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);

        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = item.CreatedUtc,
            Op = "add",
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
            SourceHint = item.SourceHint,
            DerivedFrom = item.DerivedFromItemIds.Count > 0 ? item.DerivedFromItemIds : null,
            CreatedBy = item.CreatedBy,
            Chars = item.CharCount,
        });
        SyncAgentManifest(project);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).IndexItem(project, item, body));
        return new LibraryAddResult(item, project.Id, Reused: false, Linked: false);
        }
    }

    /// <summary>The text of each source as it is now, so a later change can be seen.</summary>
    private Dictionary<string, string>? HashSources(IReadOnlyCollection<string> sourceIds)
    {
        if (sourceIds.Count == 0)
        {
            return null;
        }

        var hashes = new Dictionary<string, string>();
        foreach (var project in LoadProjectsUnlocked())
        {
            foreach (var source in project.Items.Where(i => sourceIds.Contains(i.Id, StringComparer.OrdinalIgnoreCase)))
            {
                string? hash = source.IsLink
                    ? TryHashItemFile(source.LinkedProjectId!, source.LinkedItemId!)
                    : TryHashItemFile(project.Id, source.Id);
                if (hash is not null)
                {
                    hashes[sourceIds.First(id => string.Equals(id, source.Id, StringComparison.OrdinalIgnoreCase))] = hash;
                }
            }
        }

        return hashes.Count == 0 ? null : hashes;
    }

    /// <summary>
    /// Hash of the text in the file, which also notices edits made outside Folio. Null when it cannot be
    /// read. An unchanged file is read once.
    /// </summary>
    internal string? TryHashItemFile(string projectId, string itemId)
    {
        if (!TryGetItemFileStamp(projectId, itemId, out long ticks, out long length))
        {
            return null;
        }

        string path = ItemFilePath(projectId, itemId);
        if (FileHashes.TryGetValue(path, out var known) && known.Ticks == ticks && known.Length == length)
        {
            return known.Hash;
        }

        try
        {
            string hash = LibraryContentIdentity.Hash(File.ReadAllText(path));
            FileHashes[path] = (ticks, length, hash);
            return hash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Ticks, long Length, string Hash)> FileHashes =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The stored item with exactly this text, in any project.</summary>
    public (LibraryProject Project, LibraryItem Item)? FindSameContent(string? markdown)
    {
        EnsureInitialized();
        string hash = LibraryContentIdentity.Hash(markdown);
        foreach (var project in LoadProjectsUnlocked())
        {
            foreach (var item in project.Items)
            {
                if (item.IsLink || !string.IsNullOrWhiteSpace(item.Audience))
                {
                    continue;
                }

                string itemHash = item.ContentHash ?? string.Empty;
                if (string.IsNullOrWhiteSpace(itemHash))
                {
                    try
                    {
                        itemHash = LibraryContentIdentity.Hash(ReadItemMarkdownUnlocked(project.Id, item.Id, followLinks: false));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }
                }

                if (string.Equals(itemHash, hash, StringComparison.OrdinalIgnoreCase))
                {
                    return (project, item);
                }
            }
        }

        return null;
    }

    public LibraryItem UpdateMarkdownItem(
        string projectId,
        string itemId,
        string title,
        string markdown)
    {
        lock (_lock)
        {
            return UpdateMarkdownItemUnlocked(projectId, itemId, title, markdown);
        }
    }

    private LibraryItem UpdateMarkdownItemUnlocked(
        string projectId,
        string itemId,
        string title,
        string markdown)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var item = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Library item not found.");
        if (item.IsLink)
        {
            return UpdateMarkdownItemUnlocked(item.LinkedProjectId!, item.LinkedItemId!, title, markdown);
        }

        string body = markdown ?? string.Empty;
        KeepEarlierVersion(project, item, body);
        item.Title = string.IsNullOrWhiteSpace(title) ? item.Title : SanitizeTitle(title.Trim());
        item.Blurb = ProjectAgentSync.MakeBlurb(body);
        item.CharCount = body.Length;
        string newHash = LibraryContentIdentity.Hash(body);
        if (!string.Equals(item.ContentHash, newHash, StringComparison.OrdinalIgnoreCase))
        {
            item.ChangedUtc = DateTimeOffset.UtcNow;
        }

        item.ContentHash = newHash;
        project.UpdatedUtc = DateTimeOffset.UtcNow;

        string path = ItemFilePath(projectId, item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, body);
        SaveProject(project);

        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow,
            Op = "update",
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
            CreatedBy = item.CreatedBy,
            Chars = item.CharCount,
        });
        SyncAgentManifest(project);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).IndexItem(project, item, body));
        return item;
    }

    public void SetItemPair(string projectId, string itemId, string? audience, string? pairItemId)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var item = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Library item not found.");
        if (!string.IsNullOrWhiteSpace(audience))
        {
            item.Audience = audience.Trim();
        }

        if (!string.IsNullOrWhiteSpace(pairItemId))
        {
            item.PairItemId = pairItemId.Trim();
        }
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        SyncAgentManifest(project);
    }

    public void SetProjectRole(string projectId, string? role)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        project.Role = string.IsNullOrWhiteSpace(role) ? null : role.Trim();
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        SyncAgentManifest(project);
    }

    /// <summary>
    /// Saves markdown into the project's linked workspace (required) and registers it in the library.
    /// </summary>
    public (LibraryItem Item, string FilePath) SaveMarkdownToProjectWorkspace(
        string projectId,
        string fileName,
        string markdown,
        LibraryItemKind kind = LibraryItemKind.Source,
        IReadOnlyList<string>? derivedFromItemIds = null,
        string? createdBy = null)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        if (string.IsNullOrWhiteSpace(project.WorkspaceRootPath))
        {
            throw new InvalidOperationException(
                "This project has no linked folder. Link a folder (e.g. under Documents) first.");
        }

        Directory.CreateDirectory(project.WorkspaceRootPath);
        string safeName = SanitizeFileName(fileName);
        if (!safeName.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
            !safeName.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".md";
        }

        var existing = FindSameContent(markdown);
        if (existing is not null &&
            string.Equals(existing.Value.Project.Id, projectId, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(existing.Value.Item.SourceHint) &&
            File.Exists(existing.Value.Item.SourceHint))
        {
            return (existing.Value.Item, existing.Value.Item.SourceHint!);
        }

        string fullPath = Path.Combine(project.WorkspaceRootPath, safeName);
        fullPath = EnsureUniqueFilePath(fullPath);
        AtomicFile.WriteAllText(fullPath, markdown ?? string.Empty);

        var item = AddMarkdownItem(
            projectId,
            Path.GetFileNameWithoutExtension(fullPath),
            markdown ?? string.Empty,
            kind,
            sourceHint: fullPath,
            derivedFromItemIds,
            createdBy ?? LibraryCreatedBy.User);

        return (item, fullPath);
    }

    public string ReadItemMarkdown(string projectId, string itemId) =>
        ReadItemMarkdownUnlocked(projectId, itemId, followLinks: true);

    public bool TryGetItemFileStamp(string projectId, string itemId, out long writeTicks, out long length)
    {
        writeTicks = 0;
        length = 0;
        try
        {
            var info = new FileInfo(ItemFilePath(projectId, itemId));
            if (!info.Exists)
            {
                return false;
            }

            writeTicks = info.LastWriteTimeUtc.Ticks;
            length = info.Length;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<LibraryProject> FindProjectsLinkingTo(string projectId, string itemId)
    {
        return ListProjects()
            .Where(p => p.Items.Any(i =>
                i.IsLink &&
                string.Equals(i.LinkedProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(i.LinkedItemId, itemId, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public void HideFromMemory(string projectId, string itemId)
    {
        lock (_lock)
        {
            SetHiddenFromMemory(projectId, itemId, hidden: true);
        }
    }

    public void RestoreToMemory(string projectId, string itemId)
    {
        lock (_lock)
        {
            SetHiddenFromMemory(projectId, itemId, hidden: false);
        }
    }

    /// <summary>
    /// Records that a newer item takes the place of this one, or removes that mark when
    /// <paramref name="newItemId"/> is null. Both items and their texts stay as they are.
    /// </summary>
    public void SetReplacedBy(string projectId, string itemId, string? newItemId)
    {
        lock (_lock)
        {
            var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
            var item = project.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Library item not found.");
            if (item.IsLink)
            {
                SetReplacedBy(item.LinkedProjectId!, item.LinkedItemId!, newItemId);
                return;
            }

            LibraryItem? newer = null;
            if (newItemId is not null)
            {
                var all = ListProjects().SelectMany(p => p.Items)
                    .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                if (all.TryGetValue(newItemId, out newer) && newer.IsLink)
                {
                    all.TryGetValue(newer.LinkedItemId!, out newer);
                }

                if (newer is null)
                {
                    throw new InvalidOperationException("The newer item was not found in the library.");
                }

                // Walking on from the newer item must never lead back here.
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var step = newer; step is not null && seen.Add(step.Id);)
                {
                    if (string.Equals(step.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            step == newer
                                ? "An item cannot replace itself."
                                : $"\"{newer.Title}\" is itself marked as replaced by \"{item.Title}\". Remove that mark first.");
                    }

                    step = step.ReplacedByItemId is { } next ? all.GetValueOrDefault(next) : null;
                }
            }

            item.ReplacedByItemId = newer?.Id;
            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            AppendProvenance(project, new ProvenanceEvent
            {
                Utc = DateTimeOffset.UtcNow,
                Op = newer is null ? "not-replaced" : "replaced",
                ItemId = item.Id,
                Title = item.Title,
                Kind = item.Kind,
                Note = newer?.Id,
            });
        }
    }

    public IReadOnlyList<(LibraryProject Project, LibraryItem Item)> ListHiddenFromMemory()
    {
        var list = new List<(LibraryProject, LibraryItem)>();
        foreach (var project in ListProjects())
        {
            foreach (var item in project.Items.Where(i => i.HiddenFromMemory && !i.IsLink && !i.IsCompanionCopy))
            {
                list.Add((project, item));
            }
        }

        return list;
    }

    public void RemoveItem(string projectId, string itemId) =>
        RemoveItem(projectId, itemId, removeEverywhere: true);

    public void RemoveItem(string projectId, string itemId, bool removeEverywhere)
    {
        lock (_lock)
        {
            RemoveItemUnlocked(projectId, itemId, removeEverywhere);
        }
    }

    private void RemoveItemUnlocked(string projectId, string itemId, bool removeEverywhere)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var removed = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (removed is null)
        {
            return;
        }

        if (!removed.IsLink)
        {
            WriteTrashCopy(project, removed);
        }

        if (!removeEverywhere && removed.IsLink)
        {
            // The linked project keeps the canonical text.
        }
        else if (removed is not null && !removed.IsLink)
        {
            if (removeEverywhere)
            {
                RemoveLinksTo(projectId, itemId);
            }
            else
            {
                PromoteLinksToItem(projectId, itemId);
            }
        }

        project.Items.RemoveAll(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        project.FocusItemIds.RemoveAll(id => string.Equals(id, itemId, StringComparison.OrdinalIgnoreCase));
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);

        string path = ItemFilePath(projectId, itemId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        if (removed is { IsLink: false })
        {
            string images = Path.Combine(Path.GetDirectoryName(path)!, removed.Id + "_images");
            if (Directory.Exists(images))
            {
                Directory.Delete(images, recursive: true);
            }
        }

        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow,
            Op = "remove",
            ItemId = itemId,
            Title = removed?.Title,
            Kind = removed?.Kind,
        });
        SyncAgentManifest(project);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RemoveItem(projectId, itemId));
    }

    public ProjectAgentManifest? GetAgentManifest(string projectId)
    {
        string dir = ProjectDirectory(projectId);
        var manifest = ProjectAgentSync.TryReadManifest(dir);
        if (manifest is not null)
        {
            return manifest;
        }

        var project = GetProject(projectId);
        if (project is null)
        {
            return null;
        }

        return SyncAgentManifest(project);
    }

    public string GetProjectDirectory(string projectId) => ProjectDirectory(projectId);

    public ProjectAgentManifest SyncAgentManifest(LibraryProject project)
    {
        string dir = ProjectDirectory(project.Id);
        Directory.CreateDirectory(dir);
        var recent = ProjectAgentSync.ReadRecentProvenance(dir);
        var manifest = ProjectAgentSync.BuildManifest(project, recent);
        ProjectAgentSync.WriteManifest(dir, manifest);

        if (!string.IsNullOrWhiteSpace(project.WorkspaceRootPath))
        {
            try
            {
                Directory.CreateDirectory(project.WorkspaceRootPath);
                ProjectAgentSync.WriteManifest(project.WorkspaceRootPath, manifest);
                WriteWorkspaceLink(project.WorkspaceRootPath, project.Id);
                MirrorProvenanceTail(dir, project.WorkspaceRootPath);
            }
            catch
            {
                // Workspace may be offline / unwritable; library copy remains authoritative.
            }
        }

        return manifest;
    }

    private void SetHiddenFromMemory(string projectId, string itemId, bool hidden)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var item = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Library item not found.");
        if (item.IsLink)
        {
            SetHiddenFromMemory(item.LinkedProjectId!, item.LinkedItemId!, hidden);
            return;
        }

        item.HiddenFromMemory = hidden;
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        foreach (var other in ListProjects())
        {
            bool changed = false;
            foreach (var link in other.Items.Where(i =>
                         i.IsLink &&
                         string.Equals(i.LinkedProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(i.LinkedItemId, itemId, StringComparison.OrdinalIgnoreCase)))
            {
                link.HiddenFromMemory = hidden;
                changed = true;
            }

            if (changed)
            {
                SaveProject(other);
            }
        }

        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow,
            Op = hidden ? "hide-memory" : "restore-memory",
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
        });
        TrySyncMemory(() =>
        {
            var memory = GeometricMemoryStore.ForLibrary(this);
            if (hidden)
            {
                memory.RemoveItem(project.Id, item.Id);
            }
            else
            {
                memory.IndexItem(project, item, ReadItemMarkdown(project.Id, item.Id));
            }
        });
    }

    private void MoveProjectToTrash(string projectId, string directory)
    {
        var project = TryLoadProject(projectId);
        string name = string.IsNullOrWhiteSpace(project?.Name) ? projectId : project!.Name;
        string trashDir = Path.Combine(_root, "trash", TrashStamp() + "-project-" + SanitizeId(projectId));
        Directory.CreateDirectory(trashDir);
        var record = new TrashRecord
        {
            ProjectId = projectId,
            ProjectName = name,
            IsProject = true,
            Item = new LibraryItem { Id = projectId, Title = "Project: " + name },
        };
        AtomicFile.WriteAllText(
            Path.Combine(trashDir, "item.json"),
            JsonSerializer.Serialize(record, JsonOptions));
        Directory.Move(directory, Path.Combine(trashDir, "project"));
    }

    private LibraryItem RestoreTrashedProject(string trashDirectory, TrashRecord record)
    {
        string target = ProjectDirectory(record.ProjectId);
        if (Directory.Exists(target))
        {
            throw new InvalidOperationException("This project is already in the library.");
        }

        Directory.CreateDirectory(ProjectsDirectory);
        Directory.Move(Path.Combine(trashDirectory, "project"), target);
        var index = LoadIndex();
        if (!index.ProjectIds.Contains(record.ProjectId, StringComparer.OrdinalIgnoreCase))
        {
            index.ProjectIds.Add(record.ProjectId);
            SaveIndex(index);
        }

        Directory.Delete(trashDirectory, recursive: true);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).Rebuild(this));
        return record.Item;
    }

    /// <summary>Keeps the text that an update replaces, so a re-import never silently loses edits.</summary>
    private void KeepEarlierVersion(LibraryProject project, LibraryItem item, string newBody)
    {
        string path = ItemFilePath(project.Id, item.Id);
        if (!File.Exists(path))
        {
            return;
        }

        string current = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(current) || LibraryContentIdentity.SameContent(current, newBody))
        {
            return;
        }

        string trashRoot = Path.Combine(_root, "trash");
        string suffix = "-earlier-" + SanitizeId(item.Id);
        string trashDir = Path.Combine(trashRoot, TrashStamp() + suffix);
        Directory.CreateDirectory(trashDir);
        AtomicFile.WriteAllText(Path.Combine(trashDir, "item.md"), current);
        AtomicFile.WriteAllText(
            Path.Combine(trashDir, "item.json"),
            JsonSerializer.Serialize(
                new TrashRecord
                {
                    ProjectId = project.Id,
                    ProjectName = project.Name,
                    IsEarlierVersion = true,
                    Item = item,
                },
                JsonOptions));

        foreach (string old in Directory.GetDirectories(trashRoot, "*" + suffix)
                     .OrderByDescending(d => d, StringComparer.Ordinal)
                     .Skip(MaxEarlierVersions))
        {
            Directory.Delete(old, recursive: true);
        }
    }

    private static string TrashStamp() => DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'");

    private void WriteTrashCopy(LibraryProject project, LibraryItem item)
    {
        string trashDir = Path.Combine(_root, "trash", TrashStamp() + "-" + item.Id);
        Directory.CreateDirectory(trashDir);
        var record = new TrashRecord
        {
            ProjectId = project.Id,
            ProjectName = project.Name,
            Item = item,
        };
        File.WriteAllText(
            Path.Combine(trashDir, "item.json"),
            JsonSerializer.Serialize(record, JsonOptions));
        string source = ItemFilePath(project.Id, item.Id);
        if (!File.Exists(source))
        {
            throw new InvalidOperationException("Cannot move the item to trash because its Markdown file is missing.");
        }

        File.Copy(source, Path.Combine(trashDir, "item.md"), overwrite: false);
        string images = Path.Combine(Path.GetDirectoryName(source)!, item.Id + "_images");
        if (Directory.Exists(images))
        {
            CopyDirectory(images, Path.Combine(trashDir, "images"));
        }
    }

    public IReadOnlyList<TrashRecord> ListTrash()
    {
        string trashRoot = Path.Combine(_root, "trash");
        if (!Directory.Exists(trashRoot))
        {
            return Array.Empty<TrashRecord>();
        }

        var list = new List<TrashRecord>();
        foreach (string dir in Directory.GetDirectories(trashRoot).OrderByDescending(d => d))
        {
            string jsonPath = Path.Combine(dir, "item.json");
            if (!File.Exists(jsonPath))
            {
                continue;
            }

            TrashRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<TrashRecord>(File.ReadAllText(jsonPath), JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                CrashLog.Write("ListTrash " + dir, ex);
                continue;
            }

            if (record is null)
            {
                continue;
            }

            record.TrashDirectory = dir;
            list.Add(record);
        }

        return list;
    }

    public LibraryItem RestoreTrash(string trashDirectory)
    {
        lock (_lock)
        {
            return RestoreTrashUnlocked(trashDirectory);
        }
    }

    private LibraryItem RestoreTrashUnlocked(string trashDirectory)
    {
        string jsonPath = Path.Combine(trashDirectory, "item.json");
        var record = JsonSerializer.Deserialize<TrashRecord>(File.ReadAllText(jsonPath), JsonOptions)
                     ?? throw new InvalidOperationException("Trash record is unreadable.");
        if (record.IsProject)
        {
            return RestoreTrashedProject(trashDirectory, record);
        }

        if (record.IsEarlierVersion)
        {
            // The current version stays. The earlier text comes back beside it as its own item.
            record.Item.Id = Guid.NewGuid().ToString("N");
            record.Item.Title = SanitizeTitle(record.Item.Title + " (earlier version)");
            record.Item.SourceHint = null;
            record.Item.PairItemId = null;
            string text = File.ReadAllText(Path.Combine(trashDirectory, "item.md"));
            record.Item.CharCount = text.Length;
            record.Item.Blurb = ProjectAgentSync.MakeBlurb(text);
            record.Item.ContentHash = LibraryContentIdentity.Hash(text);
        }

        var project = GetProject(record.ProjectId);
        if (project is null)
        {
            var memory = new MemoryLibraryStore(this).EnsureProject();
            project = memory;
        }

        if (project.Items.Any(i => string.Equals(i.Id, record.Item.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("An item with this id is already in the project.");
        }

        string dest = ItemFilePath(project.Id, record.Item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(Path.Combine(trashDirectory, "item.md"), dest, overwrite: false);
        string images = Path.Combine(trashDirectory, "images");
        if (Directory.Exists(images))
        {
            CopyDirectory(images, Path.Combine(Path.GetDirectoryName(dest)!, record.Item.Id + "_images"));
        }

        record.Item.LinkedProjectId = null;
        record.Item.LinkedItemId = null;
        project.Items.Add(record.Item);
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow,
            Op = "restore-trash",
            ItemId = record.Item.Id,
            Title = record.Item.Title,
            Kind = record.Item.Kind,
        });
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).IndexItem(
            project,
            record.Item,
            File.ReadAllText(dest)));
        Directory.Delete(trashDirectory, recursive: true);
        return record.Item;
    }

    public void EmptyTrash()
    {
        lock (_lock)
        {
            string trashRoot = Path.Combine(_root, "trash");
            if (Directory.Exists(trashRoot))
            {
                Directory.Delete(trashRoot, recursive: true);
            }
        }
    }

    private void RemoveLinksTo(string projectId, string itemId)
    {
        foreach (var project in LoadProjectsUnlocked())
        {
            int removed = project.Items.RemoveAll(i =>
                i.IsLink &&
                string.Equals(i.LinkedProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(i.LinkedItemId, itemId, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                project.UpdatedUtc = DateTimeOffset.UtcNow;
                SaveProject(project);
                SyncAgentManifest(project);
            }
        }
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

    private void AppendProvenance(LibraryProject project, ProvenanceEvent evt)
    {
        string dir = ProjectDirectory(project.Id);
        ProjectAgentSync.AppendProvenance(dir, evt);
        if (!string.IsNullOrWhiteSpace(project.WorkspaceRootPath))
        {
            try
            {
                Directory.CreateDirectory(project.WorkspaceRootPath);
                ProjectAgentSync.AppendProvenance(project.WorkspaceRootPath, evt);
            }
            catch
            {
                // Best effort.
            }
        }
    }

    private static void MirrorProvenanceTail(string libraryProjectDir, string workspaceRoot)
    {
        string src = ProjectAgentSync.ProvenancePath(libraryProjectDir);
        if (!File.Exists(src))
        {
            return;
        }

        File.Copy(src, ProjectAgentSync.ProvenancePath(workspaceRoot), overwrite: true);
    }

    private static void WriteWorkspaceLink(string workspaceRoot, string projectId)
    {
        var link = new Dictionary<string, string>
        {
            ["schema"] = "folio-project-link/1",
            ["projectId"] = projectId,
            ["readMeFirst"] = "This folder is linked to a Folio library project. Read agent.json first.",
        };
        string json = JsonSerializer.Serialize(link, JsonOptions);
        File.WriteAllText(Path.Combine(workspaceRoot, "folio-project.json"), json);

        // Compat: leave a readable pointer for older MDReader workspaces.
        string legacy = Path.Combine(workspaceRoot, "mdreader-project.json");
        if (File.Exists(legacy))
        {
            try { File.WriteAllText(legacy, json); } catch { /* best effort */ }
        }
    }

    private void TrySyncMemory(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Memory indexing must never break library writes.
        }
    }

    private void TrySyncGuidance(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Guidance defaults must never break library init.
        }
    }

    private LibraryAddResult ReuseOrLink(
        LibraryProject target,
        LibraryProject canonicalProject,
        LibraryItem canonical,
        string title,
        LibraryItemKind kind,
        string? sourceHint,
        string? createdBy)
    {
        if (string.Equals(target.Id, canonicalProject.Id, StringComparison.OrdinalIgnoreCase))
        {
            AppendProvenance(target, new ProvenanceEvent
            {
                Utc = DateTimeOffset.UtcNow,
                Op = "reuse",
                ItemId = canonical.Id,
                Title = canonical.Title,
                Kind = canonical.Kind,
                SourceHint = sourceHint,
                CreatedBy = createdBy,
                Note = "same information already stored",
            });
            return new LibraryAddResult(canonical, target.Id, Reused: true, Linked: false);
        }

        var existingLink = target.Items.FirstOrDefault(i =>
            i.IsLink &&
            string.Equals(i.LinkedProjectId, canonicalProject.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(i.LinkedItemId, canonical.Id, StringComparison.OrdinalIgnoreCase));
        if (existingLink is not null)
        {
            return new LibraryAddResult(existingLink, target.Id, Reused: true, Linked: true);
        }

        var alreadyHere = target.Items.FirstOrDefault(i =>
            string.Equals(i.Id, canonical.Id, StringComparison.OrdinalIgnoreCase));
        if (alreadyHere is not null)
        {
            return new LibraryAddResult(alreadyHere, target.Id, Reused: true, Linked: alreadyHere.IsLink);
        }

        var link = CreateLinkItem(target, canonicalProject, canonical, title, kind, sourceHint, createdBy);
        return new LibraryAddResult(link, target.Id, Reused: true, Linked: true);
    }

    private LibraryItem CreateLinkItem(
        LibraryProject target,
        LibraryProject canonicalProject,
        LibraryItem canonical,
        string title,
        LibraryItemKind kind,
        string? sourceHint,
        string? createdBy)
    {
        var item = new LibraryItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = string.IsNullOrWhiteSpace(title) ? canonical.Title : SanitizeTitle(title.Trim()),
            Kind = kind,
            CreatedUtc = DateTimeOffset.UtcNow,
            SourceHint = string.IsNullOrWhiteSpace(sourceHint) ? canonical.SourceHint : sourceHint.Trim(),
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? LibraryCreatedBy.User : createdBy.Trim(),
            Blurb = canonical.Blurb,
            CharCount = canonical.CharCount,
            ContentHash = canonical.ContentHash,
            LinkedProjectId = canonicalProject.Id,
            LinkedItemId = canonical.Id,
        };

        string path = ItemFilePath(target.Id, item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, LinkPointerMarkdown(canonicalProject.Id, canonical.Id, canonical.Title));
        target.Items.Add(item);
        target.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(target);
        AppendProvenance(target, new ProvenanceEvent
        {
            Utc = item.CreatedUtc,
            Op = "link",
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
            SourceHint = item.SourceHint,
            CreatedBy = item.CreatedBy,
            Note = canonicalProject.Id + "/" + canonical.Id,
        });
        SyncAgentManifest(target);
        return item;
    }

    /// <summary>
    /// Drops generated human/AI copies so a project keeps the original documents.
    /// </summary>
    public void RemoveCompanionCopies()
    {
        _companionsChecked = false;
        EnsureInitialized();
    }

    private void TryRemoveCompanionCopies()
    {
        bool removedAny;
        lock (_lock)
        {
            if (_removingCompanions)
            {
                return;
            }

            _removingCompanions = true;
            try
            {
                removedAny = RemoveCompanionCopiesUnlocked();
            }
            finally
            {
                _removingCompanions = false;
            }
        }

        if (removedAny)
        {
            TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).Rebuild(this));
        }
    }

    private bool RemoveCompanionCopiesUnlocked()
    {
        bool removedAny = false;
        foreach (var project in LoadProjectsUnlocked())
        {
            var companions = project.Items.Where(i => i.IsCompanionCopy).ToList();
            bool stalePairs = project.Items.Any(i =>
                !string.IsNullOrWhiteSpace(i.PairItemId) &&
                project.Items.All(other =>
                    !string.Equals(other.Id, i.PairItemId, StringComparison.OrdinalIgnoreCase) ||
                    other.IsCompanionCopy));
            if (companions.Count == 0 && !stalePairs)
            {
                continue;
            }

            var remainingIds = project.Items
                .Where(i => !i.IsCompanionCopy)
                .Select(i => i.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var companion in companions)
            {
                string? originalId = companion.DerivedFromItemIds
                    .FirstOrDefault(id => remainingIds.Contains(id));
                if (!string.IsNullOrWhiteSpace(originalId))
                {
                    for (int i = 0; i < project.FocusItemIds.Count; i++)
                    {
                        if (string.Equals(project.FocusItemIds[i], companion.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            project.FocusItemIds[i] = originalId;
                        }
                    }
                }
                else
                {
                    project.FocusItemIds.RemoveAll(id =>
                        string.Equals(id, companion.Id, StringComparison.OrdinalIgnoreCase));
                }

                project.Items.RemoveAll(i =>
                    string.Equals(i.Id, companion.Id, StringComparison.OrdinalIgnoreCase));

                string path = ItemFilePath(project.Id, companion.Id);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                AppendProvenance(project, new ProvenanceEvent
                {
                    Utc = DateTimeOffset.UtcNow,
                    Op = "remove",
                    ItemId = companion.Id,
                    Title = companion.Title,
                    Kind = companion.Kind,
                    Note = "removed generated companion copy",
                });
                TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RemoveItem(project.Id, companion.Id));
            }

            foreach (var item in project.Items)
            {
                if (!string.IsNullOrWhiteSpace(item.PairItemId) &&
                    project.Items.All(other =>
                        !string.Equals(other.Id, item.PairItemId, StringComparison.OrdinalIgnoreCase)))
                {
                    item.PairItemId = null;
                }
            }

            project.FocusItemIds = project.FocusItemIds
                .Where(id => remainingIds.Contains(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            SyncAgentManifest(project);
            removedAny = true;
        }

        return removedAny;
    }

    private void TryDeduplicate()
    {
        lock (_lock)
        {
            if (_deduplicating)
            {
                return;
            }

            var index = LoadIndex();
            if (index.DedupVersion >= 1)
            {
                return;
            }

            _deduplicating = true;
            try
            {
                DeduplicateUnlocked();
                index = LoadIndex();
                index.DedupVersion = 1;
                SaveIndex(index);
            }
            finally
            {
                _deduplicating = false;
            }
        }

        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).Rebuild(this));
    }

    private void DeduplicateUnlocked()
    {
        var projects = LoadProjectsUnlocked();
        var records = new List<DedupRecord>();
        foreach (var project in projects)
        {
            bool changed = false;
            foreach (var item in project.Items)
            {
                if (item.IsLink || !string.IsNullOrWhiteSpace(item.Audience))
                {
                    continue;
                }

                string markdown;
                try
                {
                    markdown = ReadItemMarkdownUnlocked(project.Id, item.Id, followLinks: false);
                }
                catch
                {
                    continue;
                }

                string hash = LibraryContentIdentity.Hash(markdown);
                if (!string.Equals(item.ContentHash, hash, StringComparison.OrdinalIgnoreCase))
                {
                    item.ContentHash = hash;
                    changed = true;
                }

                records.Add(new DedupRecord(project, item, hash));
            }

            if (changed)
            {
                SaveProject(project);
            }
        }

        var groups = GroupDuplicates(records);
        foreach (var group in groups)
        {
            if (group.Count < 2)
            {
                continue;
            }

            var canonical = group
                .OrderBy(r => r.Item.CreatedUtc)
                .ThenBy(r => r.Project.Id, StringComparer.OrdinalIgnoreCase)
                .First();

            foreach (var extra in group)
            {
                if (ReferenceEquals(extra, canonical) ||
                    (string.Equals(extra.Project.Id, canonical.Project.Id, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(extra.Item.Id, canonical.Item.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (string.Equals(extra.Project.Id, canonical.Project.Id, StringComparison.OrdinalIgnoreCase))
                {
                    extra.Project.Items.RemoveAll(i =>
                        string.Equals(i.Id, extra.Item.Id, StringComparison.OrdinalIgnoreCase));
                    extra.Project.FocusItemIds.RemoveAll(id =>
                        string.Equals(id, extra.Item.Id, StringComparison.OrdinalIgnoreCase));
                    extra.Project.UpdatedUtc = DateTimeOffset.UtcNow;
                    SaveProject(extra.Project);
                    AppendProvenance(extra.Project, new ProvenanceEvent
                    {
                        Utc = DateTimeOffset.UtcNow,
                        Op = "dedupe",
                        ItemId = extra.Item.Id,
                        Title = extra.Item.Title,
                        Kind = extra.Item.Kind,
                        Note = "kept " + canonical.Item.Id,
                    });
                    SyncAgentManifest(extra.Project);
                    TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RemoveItem(extra.Project.Id, extra.Item.Id));
                    continue;
                }

                extra.Item.LinkedProjectId = canonical.Project.Id;
                extra.Item.LinkedItemId = canonical.Item.Id;
                extra.Item.ContentHash = canonical.Item.ContentHash ?? canonical.Hash;
                extra.Project.UpdatedUtc = DateTimeOffset.UtcNow;
                SaveProject(extra.Project);
                AppendProvenance(extra.Project, new ProvenanceEvent
                {
                    Utc = DateTimeOffset.UtcNow,
                    Op = "link",
                    ItemId = extra.Item.Id,
                    Title = extra.Item.Title,
                    Kind = extra.Item.Kind,
                    Note = canonical.Project.Id + "/" + canonical.Item.Id,
                });
                SyncAgentManifest(extra.Project);
                TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).RemoveItem(extra.Project.Id, extra.Item.Id));
            }
        }
    }

    private static List<List<DedupRecord>> GroupDuplicates(List<DedupRecord> records)
    {
        var parent = Enumerable.Range(0, records.Count).ToArray();
        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        void Union(int a, int b)
        {
            int pa = Find(a);
            int pb = Find(b);
            if (pa != pb)
            {
                parent[pb] = pa;
            }
        }

        var byHash = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < records.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(records[i].Hash))
            {
                if (byHash.TryGetValue(records[i].Hash, out int existing))
                {
                    Union(existing, i);
                }
                else
                {
                    byHash[records[i].Hash] = i;
                }
            }

        }

        return records
            .Select((record, index) => (record, root: Find(index)))
            .GroupBy(x => x.root)
            .Select(g => g.Select(x => x.record).ToList())
            .ToList();
    }

    private void PromoteLinksToProject(string projectId)
    {
        foreach (var project in LoadProjectsUnlocked())
        {
            if (string.Equals(project.Id, projectId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var item in project.Items.Where(i =>
                         i.IsLink &&
                         string.Equals(i.LinkedProjectId, projectId, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                PromoteLinkToCanonical(project, item);
            }
        }
    }

    private void PromoteLinksToItem(string projectId, string itemId)
    {
        LibraryItem? successor = null;
        LibraryProject? successorProject = null;
        foreach (var project in LoadProjectsUnlocked())
        {
            foreach (var item in project.Items.Where(i =>
                         i.IsLink &&
                         string.Equals(i.LinkedProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(i.LinkedItemId, itemId, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (successor is null)
                {
                    PromoteLinkToCanonical(project, item);
                    successor = project.Items.First(i => string.Equals(i.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                    successorProject = project;
                    continue;
                }

                item.LinkedProjectId = successorProject!.Id;
                item.LinkedItemId = successor.Id;
                SaveProject(project);
                SyncAgentManifest(project);
            }
        }
    }

    private void PromoteLinkToCanonical(LibraryProject project, LibraryItem item)
    {
        string markdown;
        try
        {
            markdown = ReadItemMarkdownUnlocked(item.LinkedProjectId!, item.LinkedItemId!, followLinks: true);
        }
        catch
        {
            markdown = SafeRead(project.Id, item.Id);
            if (markdown.Contains("folio-link:", StringComparison.OrdinalIgnoreCase))
            {
                markdown = string.Empty;
            }
        }

        string path = ItemFilePath(project.Id, item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, markdown);
        var sourceProject = TryLoadProject(item.LinkedProjectId ?? string.Empty);
        var sourceItem = sourceProject?.Items.FirstOrDefault(i =>
            string.Equals(i.Id, item.LinkedItemId, StringComparison.OrdinalIgnoreCase));
        if (sourceItem is not null)
        {
            item.HiddenFromMemory = sourceItem.HiddenFromMemory;
        }

        item.LinkedProjectId = null;
        item.LinkedItemId = null;
        item.CharCount = markdown.Length;
        item.Blurb = ProjectAgentSync.MakeBlurb(markdown);
        item.ContentHash = LibraryContentIdentity.Hash(markdown);

        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);
        SyncAgentManifest(project);
        TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).IndexItem(project, item, markdown));
    }

    private string ReadItemMarkdownUnlocked(string projectId, string itemId, bool followLinks, int depth = 0)
    {
        var project = TryLoadProject(projectId);
        var item = project?.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (followLinks && item is not null && item.IsLink && depth < 8)
        {
            try
            {
                return ReadItemMarkdownUnlocked(item.LinkedProjectId!, item.LinkedItemId!, followLinks: true, depth + 1);
            }
            catch
            {
                // Fall back to a leftover local copy if the canonical file is missing.
            }
        }

        string path = ItemFilePath(projectId, itemId);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Library item file not found.", path);
        }

        return File.ReadAllText(path);
    }

    private List<LibraryProject> LoadProjectsUnlocked()
    {
        var index = LoadIndex();
        var projects = new List<LibraryProject>();
        foreach (string id in index.ProjectIds)
        {
            var project = TryLoadProject(id);
            if (project is not null)
            {
                projects.Add(project);
            }
        }

        return projects;
    }

    private string SafeRead(string projectId, string itemId)
    {
        try
        {
            return ReadItemMarkdownUnlocked(projectId, itemId, followLinks: true);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string LinkPointerMarkdown(string projectId, string itemId, string title) =>
        "<!-- folio-link: " + projectId + "/" + itemId + " -->" + Environment.NewLine +
        "Linked library item. The stored text lives once as \"" + title + "\"." + Environment.NewLine;

    private sealed record DedupRecord(LibraryProject Project, LibraryItem Item, string Hash);

    private string IndexPath => Path.Combine(_root, "library.json");
    private string ProjectsDirectory => Path.Combine(_root, "projects");

    private string ProjectDirectory(string projectId) =>
        Path.Combine(ProjectsDirectory, SanitizeId(projectId));

    private string ProjectJsonPath(string projectId) =>
        Path.Combine(ProjectDirectory(projectId), "project.json");

    private string ItemFilePath(string projectId, string itemId) =>
        Path.Combine(ProjectDirectory(projectId), "files", SanitizeId(itemId) + ".md");

    /// <summary>
    /// Reads the project list. A damaged list is moved aside and rebuilt, first from the backup and
    /// otherwise from the project folders, so it is never mistaken for an empty library.
    /// </summary>
    private LibraryIndex LoadIndex()
    {
        if (!File.Exists(IndexPath))
        {
            return RebuildIndexFromFolders();
        }

        var index = ReadJson<LibraryIndex>(IndexPath, out bool damaged);
        if (index is not null)
        {
            return index;
        }

        var restored = ReadJson<LibraryIndex>(IndexPath + AtomicFile.BackupSuffix, out _) ?? new LibraryIndex { DedupVersion = 1 };
        foreach (string id in ProjectIdsOnDisk())
        {
            if (!restored.ProjectIds.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                restored.ProjectIds.Add(id);
            }
        }

        if (damaged && AtomicFile.Quarantine(IndexPath) is not null)
        {
            AtomicFile.WriteAllText(IndexPath, JsonSerializer.Serialize(restored, JsonOptions));
        }

        return restored;
    }

    private void SaveIndex(LibraryIndex index)
    {
        Directory.CreateDirectory(_root);
        AtomicFile.WriteAllText(IndexPath, JsonSerializer.Serialize(index, JsonOptions), keepBackup: true);
    }

    private LibraryProject? TryLoadProject(string projectId)
    {
        string path = ProjectJsonPath(projectId);
        var project = ReadJson<LibraryProject>(path, out bool damaged);
        if (project is not null)
        {
            return project;
        }

        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            return null;
        }

        var backup = ReadJson<LibraryProject>(path + AtomicFile.BackupSuffix, out _);
        if (backup is null)
        {
            return null;
        }

        if (!File.Exists(path) || (damaged && AtomicFile.Quarantine(path) is not null))
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(backup, JsonOptions));
        }

        return backup;
    }

    private void SaveProject(LibraryProject project)
    {
        Directory.CreateDirectory(ProjectDirectory(project.Id));
        AtomicFile.WriteAllText(
            ProjectJsonPath(project.Id),
            JsonSerializer.Serialize(project, JsonOptions),
            keepBackup: true);
    }

    /// <summary>
    /// Reads one JSON file. <paramref name="damaged"/> is true when the file was read but its content
    /// is broken; a file that is only locked is not damaged.
    /// </summary>
    private static T? ReadJson<T>(string path, out bool damaged)
        where T : class
    {
        damaged = false;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
                damaged = value is null;
                return value;
            }
            catch (JsonException ex)
            {
                CrashLog.Write("Library file is damaged: " + path, ex);
                damaged = true;
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 4)
                {
                    CrashLog.Write("Library file could not be read: " + path, ex);
                    return null;
                }

                Thread.Sleep(50 * attempt);
            }
        }
    }

    private static string? NormalizeWorkspacePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    private static string SanitizeId(string id)
    {
        string trimmed = (id ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Id is required.", nameof(id));
        }

        return Regex.Replace(trimmed, @"[^a-zA-Z0-9_-]", "_");
    }

    private static string SanitizeTitle(string title)
    {
        string cleaned = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length > 200 ? cleaned[..200] : cleaned;
    }

    private static string SanitizeFileName(string fileName)
    {
        string name = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "Untitled.md" : fileName.Trim());
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "Untitled.md" : name;
    }

    private static string EnsureUniqueFilePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        string? dir = Path.GetDirectoryName(path) ?? string.Empty;
        string baseName = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int i = 2; i < 1000; i++)
        {
            string candidate = Path.Combine(dir, $"{baseName}-{i}{ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(dir, $"{baseName}-{Guid.NewGuid():N}{ext}");
    }
}
