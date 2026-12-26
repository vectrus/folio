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
        Folio.App.Ingest.ImportedAssets? assets = null)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        string body = markdown ?? string.Empty;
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
        return item;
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

        string body = markdown ?? string.Empty;
        item.Title = string.IsNullOrWhiteSpace(title) ? item.Title : SanitizeTitle(title.Trim());
        item.Blurb = ProjectAgentSync.MakeBlurb(body);
        item.CharCount = body.Length;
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

    public string ReadItemMarkdown(string projectId, string itemId)
    {
        string path = ItemFilePath(projectId, itemId);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Library item file not found.", path);
        }

        return File.ReadAllText(path);
    }

    public void RemoveItem(string projectId, string itemId)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var removed = project.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        project.Items.RemoveAll(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        project.FocusItemIds.RemoveAll(id => string.Equals(id, itemId, StringComparison.OrdinalIgnoreCase));
        project.UpdatedUtc = DateTimeOffset.UtcNow;
        SaveProject(project);

        string path = ItemFilePath(projectId, itemId);
        if (File.Exists(path))
        {
            File.Delete(path);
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
