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
                SaveIndex(new LibraryIndex());
            }
        }

        TrySyncGuidance(() => GlobalGuidanceStore.ForLibrary(this).EnsureDefaults());
        TryDeduplicate();
        TryRemoveCompanionCopies();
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
        PromoteLinksToProject(projectId);
        string dir = ProjectDirectory(projectId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        lock (_lock)
        {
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
        string? pairItemId = null)
    {
        lock (_lock)
        {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        string body = markdown ?? string.Empty;
        bool companion = !string.IsNullOrWhiteSpace(audience);
        if (!companion)
        {
            var existing = FindCanonical(body, sourceHint);
            if (existing is not null)
            {
                return ReuseOrLink(project, existing.Value.Project, existing.Value.Item, title, kind, sourceHint, createdBy, body);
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

        File.WriteAllText(path, body);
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

    public (LibraryProject Project, LibraryItem Item)? FindCanonical(string? markdown, string? sourceHint)
    {
        EnsureInitialized();
        string hash = LibraryContentIdentity.Hash(markdown);
        string? hint = LibraryContentIdentity.NormalizeHint(sourceHint);
        (LibraryProject Project, LibraryItem Item)? byHint = null;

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
                    catch
                    {
                        itemHash = string.Empty;
                    }
                }

                if (!string.IsNullOrWhiteSpace(itemHash) &&
                    string.Equals(itemHash, hash, StringComparison.OrdinalIgnoreCase))
                {
                    return (project, item);
                }

                if (byHint is null && hint is not null && LibraryContentIdentity.HintsMatch(item.SourceHint, hint))
                {
                    byHint = (project, item);
                }
            }
        }

        return byHint;
    }

    public LibraryItem UpdateMarkdownItem(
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
            return UpdateMarkdownItem(item.LinkedProjectId!, item.LinkedItemId!, title, markdown);
        }

        string body = markdown ?? string.Empty;
        item.Title = string.IsNullOrWhiteSpace(title) ? item.Title : SanitizeTitle(title.Trim());
        item.Blurb = ProjectAgentSync.MakeBlurb(body);
        item.CharCount = body.Length;
        item.ContentHash = LibraryContentIdentity.Hash(body);
        project.UpdatedUtc = DateTimeOffset.UtcNow;

        string path = ItemFilePath(projectId, item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, body);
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

        var existing = FindCanonical(markdown, sourceHint: null);
        if (existing is not null &&
            string.Equals(existing.Value.Project.Id, projectId, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(existing.Value.Item.SourceHint) &&
            File.Exists(existing.Value.Item.SourceHint))
        {
            return (existing.Value.Item, existing.Value.Item.SourceHint!);
        }

        string fullPath = Path.Combine(project.WorkspaceRootPath, safeName);
        fullPath = EnsureUniqueFilePath(fullPath);
        File.WriteAllText(fullPath, markdown ?? string.Empty);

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

    private void WriteTrashCopy(LibraryProject project, LibraryItem item)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'");
        string trashDir = Path.Combine(_root, "trash", stamp + "-" + item.Id);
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

            var record = JsonSerializer.Deserialize<TrashRecord>(File.ReadAllText(jsonPath), JsonOptions);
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
        string? createdBy,
        string body)
    {
        if (string.Equals(target.Id, canonicalProject.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (LibraryContentIdentity.HintsMatch(canonical.SourceHint, sourceHint) &&
                !LibraryContentIdentity.SameContent(SafeRead(canonicalProject.Id, canonical.Id), body))
            {
                canonical = UpdateMarkdownItem(canonicalProject.Id, canonical.Id, canonical.Title, body);
            }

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
        File.WriteAllText(path, LinkPointerMarkdown(canonicalProject.Id, canonical.Id, canonical.Title));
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

                records.Add(new DedupRecord(project, item, hash, LibraryContentIdentity.NormalizeHint(item.SourceHint)));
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
        var byHint = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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

            if (!string.IsNullOrWhiteSpace(records[i].Hint))
            {
                if (byHint.TryGetValue(records[i].Hint!, out int existing))
                {
                    Union(existing, i);
                }
                else
                {
                    byHint[records[i].Hint!] = i;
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
        File.WriteAllText(path, markdown);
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

    private sealed record DedupRecord(LibraryProject Project, LibraryItem Item, string Hash, string? Hint);

    private string IndexPath => Path.Combine(_root, "library.json");
    private string ProjectsDirectory => Path.Combine(_root, "projects");

    private string ProjectDirectory(string projectId) =>
        Path.Combine(ProjectsDirectory, SanitizeId(projectId));

    private string ProjectJsonPath(string projectId) =>
        Path.Combine(ProjectDirectory(projectId), "project.json");

    private string ItemFilePath(string projectId, string itemId) =>
        Path.Combine(ProjectDirectory(projectId), "files", SanitizeId(itemId) + ".md");

    private LibraryIndex LoadIndex()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return new LibraryIndex();
            }

            string json = File.ReadAllText(IndexPath);
            return JsonSerializer.Deserialize<LibraryIndex>(json, JsonOptions) ?? new LibraryIndex();
        }
        catch
        {
            return new LibraryIndex();
        }
    }

    private void SaveIndex(LibraryIndex index)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(index, JsonOptions));
    }

    private LibraryProject? TryLoadProject(string projectId)
    {
        try
        {
            string path = ProjectJsonPath(projectId);
            if (!File.Exists(path))
            {
                return null;
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<LibraryProject>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private void SaveProject(LibraryProject project)
    {
        Directory.CreateDirectory(ProjectDirectory(project.Id));
        File.WriteAllText(ProjectJsonPath(project.Id), JsonSerializer.Serialize(project, JsonOptions));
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
