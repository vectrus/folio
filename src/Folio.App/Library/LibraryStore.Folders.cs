using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Folio.App.Library;

/// <summary>
/// The library is the folder on disk. Every folder under <see cref="Root"/> is a project and every document
/// in it is an item, under the same name. Folio's own records live in the hidden ".folio" folder.
/// </summary>
public sealed partial class LibraryStore
{
    public const string RecordsFolderName = ".folio";
    private const string MarkerFileName = "folio-project.json";
    private const int KeepMissingDays = 90;
    private const int MaxFileNameLength = 120;
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(2);

    /// <summary>Folders directly under the root that belong to Folio and not to the reader.</summary>
    private static readonly HashSet<string> SystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        RecordsFolderName, "memory", "guidance", "trash", "backups", ResearchOriginStore.FolderName,
    };

    private static readonly HashSet<string> CompanionFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        MarkerFileName, "mdreader-project.json", "agent.json", "provenance.jsonl", "library.json", "library.json.bak",
        "desktop.ini", "thumbs.db",
    };

    private static readonly ConcurrentDictionary<string, long> LastSync = new(StringComparer.OrdinalIgnoreCase);

    // ---- Paths ----

    private string RecordsDirectory => Path.Combine(_root, RecordsFolderName);

    public static bool IsMarkdownFile(string? name) =>
        name is not null &&
        (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase));

    /// <summary>Documents that Folio has to convert before it can read them.</summary>
    public static bool IsImportableFile(string? name) =>
        name is not null &&
        (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase));

    /// <summary>The folder of the project, or null while it has none yet.</summary>
    private static string? FolderOf(LibraryProject project) =>
        string.IsNullOrWhiteSpace(project.WorkspaceRootPath) ? null : project.WorkspaceRootPath;

    /// <summary>
    /// Where the text of an item is. For Markdown that is the document itself. The text that Folio read from
    /// a PDF or Word file is kept with Folio's records.
    /// </summary>
    private string ItemTextPath(LibraryProject project, LibraryItem item) =>
        IsMarkdownFile(item.FileName) && FolderOf(project) is { } folder
            ? Path.Combine(folder, item.FileName!)
            : RecordTextPath(project.Id, item.Id);

    private string RecordTextPath(string projectId, string itemId) =>
        Path.Combine(ProjectDirectory(projectId), "files", SanitizeId(itemId) + ".md");

    private string ItemImagesPath(LibraryProject project, LibraryItem item) =>
        Path.Combine(Path.GetDirectoryName(ItemTextPath(project, item))!, SanitizeId(item.Id) + "_images");

    /// <summary>The document as the reader sees it in the folder, or null when it is not there.</summary>
    public string? GetDocumentPath(LibraryProject project, LibraryItem item) =>
        item.FileName is null || FolderOf(project) is not { } folder ? null : Path.Combine(folder, item.FileName);

    /// <summary>The Markdown file that holds the text of this item.</summary>
    public string GetItemTextPath(string projectId, string itemId) => ItemFilePath(projectId, itemId);

    /// <summary>True when the path is this item's document, or the place it was read from.</summary>
    public bool IsSourceOf(LibraryProject project, LibraryItem item, string? path) =>
        LibraryContentIdentity.HintsMatch(item.SourceHint, path) ||
        LibraryContentIdentity.HintsMatch(GetDocumentPath(project, item), path);

    /// <summary>The folder relative to the library, such as "projects\Tesla". Empty for the library folder itself.</summary>
    public string RelativeFolder(LibraryProject project) =>
        FolderOf(project) is not { } folder || SamePath(folder, _root) ? string.Empty : Path.GetRelativePath(_root, folder);

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder) =>
        SamePath(path, folder) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // ---- Names ----

    /// <summary>Turns a title into a name that Windows accepts, without changing more than needed.</summary>
    internal static string SafeName(string? title)
    {
        string name = (title ?? string.Empty).Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        name = name.TrimStart('.', ' ').TrimEnd('.', ' ');
        if (name.Length > MaxFileNameLength)
        {
            int end = char.IsHighSurrogate(name[MaxFileNameLength - 1]) ? MaxFileNameLength - 1 : MaxFileNameLength;
            name = name[..end].TrimEnd('.', ' ');
        }

        if (name.Length == 0)
        {
            return "Untitled";
        }

        string stem = name.Split('.')[0].TrimEnd();
        bool reserved = stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
                        (stem.Length == 4 && char.IsAsciiDigit(stem[3]) &&
                         (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)));
        return reserved ? "_" + name : name;
    }

    private static string SafeMarkdownName(string? title) =>
        SafeName(IsMarkdownFile(title) ? Path.ChangeExtension(title, null) : title) + ".md";

    /// <summary>A free name in this folder: "Name.md", then "Name (2).md".</summary>
    private static string UniqueFileName(string folder, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        string candidate = name;
        for (int i = 2; File.Exists(Path.Combine(folder, candidate)) || Directory.Exists(Path.Combine(folder, candidate)); i++)
        {
            candidate = $"{stem} ({i}){extension}";
        }

        return candidate;
    }

    private string UniqueFolder(string parent, string? name)
    {
        string safe = SafeName(name);
        string candidate = safe;
        for (int i = 2;
             Directory.Exists(Path.Combine(parent, candidate)) ||
             File.Exists(Path.Combine(parent, candidate)) ||
             (SamePath(parent, _root) && SystemFolders.Contains(candidate));
             i++)
        {
            candidate = $"{safe} ({i})";
        }

        return Path.Combine(parent, candidate);
    }

    // ---- Files of one item ----

    /// <summary>Remembers what the file looks like now, so only later changes are read again.</summary>
    private void StampItem(LibraryProject project, LibraryItem item)
    {
        if (GetDocumentPath(project, item) is not { } path)
        {
            return;
        }

        var info = new FileInfo(path);
        if (info.Exists)
        {
            item.FileTicks = info.LastWriteTimeUtc.Ticks;
            item.FileLength = info.Length;
        }
    }

    /// <summary>Writes a new Markdown document in the project folder and makes it this item's document.</summary>
    private void WriteNewDocument(LibraryProject project, LibraryItem item, string text)
    {
        string folder = EnsureFolder(project);
        item.FileName = UniqueFileName(folder, SafeMarkdownName(item.Title));
        AtomicFile.WriteAllText(Path.Combine(folder, item.FileName), text);
        StampItem(project, item);
    }

    /// <summary>Uses a document that is already in the project folder, when the source hint points at one.</summary>
    private bool TryAdoptDocument(LibraryProject project, LibraryItem item, string text)
    {
        if (LibraryContentIdentity.NormalizeHint(item.SourceHint) is not { } path ||
            FolderOf(project) is not { } folder ||
            !Path.IsPathFullyQualified(path) ||
            Path.GetDirectoryName(path) is not { } directory ||
            !SamePath(directory, folder) ||
            Path.GetFileName(path).Contains(':') ||
            !File.Exists(path))
        {
            return false;
        }

        string name = Path.GetFileName(path);
        if (project.Items.Any(i => i.Id != item.Id && string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (IsMarkdownFile(name))
        {
            if (!LibraryContentIdentity.SameContent(File.ReadAllText(path), text))
            {
                return false;
            }
        }
        else if (!IsImportableFile(name))
        {
            return false;
        }
        else
        {
            item.FileHash = HashFile(path);
        }

        item.FileName = name;
        StampItem(project, item);
        return true;
    }

    private void DeleteItemFiles(LibraryProject project, LibraryItem item)
    {
        string images = ItemImagesPath(project, item);
        if (File.Exists(ItemTextPath(project, item)))
        {
            File.Delete(ItemTextPath(project, item));
        }

        DeleteRecordText(project, item);
        if (GetDocumentPath(project, item) is { } document)
        {
            File.Delete(document);
        }

        if (Directory.Exists(images))
        {
            Directory.Delete(images, recursive: true);
        }
    }

    private void DeleteRecordText(LibraryProject project, LibraryItem item)
    {
        // File.Delete accepts a missing file, but not a missing folder.
        string path = RecordTextPath(project.Id, item.Id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Gives the document the name of a new title.</summary>
    private void RenameDocument(LibraryProject project, LibraryItem item, string newTitle)
    {
        if (GetDocumentPath(project, item) is not { } from || !File.Exists(from))
        {
            return;
        }

        string folder = Path.GetDirectoryName(from)!;
        string wanted = SafeName(IsMarkdownFile(newTitle) ? Path.ChangeExtension(newTitle, null) : newTitle) + Path.GetExtension(from);
        if (string.Equals(wanted, item.FileName, StringComparison.Ordinal))
        {
            return;
        }

        string name = string.Equals(wanted, item.FileName, StringComparison.OrdinalIgnoreCase)
            ? wanted
            : UniqueFileName(folder, wanted);
        string to = Path.Combine(folder, name);
        File.Move(from, to);
        item.FileName = name;
        RepointHint(item, from, to);
        StampItem(project, item);
    }

    private static void RepointHint(LibraryItem item, string? from, string? to)
    {
        if (to is not null && LibraryContentIdentity.HintsMatch(item.SourceHint, from))
        {
            item.SourceHint = to;
        }
    }

    /// <summary>A linked document is a full copy in its own folder. It follows the text it is linked to.</summary>
    private void RefreshLinkedDocuments(LibraryItem source, string text, IEnumerable<LibraryProject> projects)
    {
        foreach (var project in projects)
        {
            var links = project.Items.Where(i => i.IsLink && SameId(i.LinkedItemId, source.Id)).ToList();
            foreach (var link in links)
            {
                string path = ItemTextPath(project, link);
                AtomicFile.WriteAllText(path, text);
                link.ContentHash = source.ContentHash;
                link.CharCount = source.CharCount;
                link.Blurb = source.Blurb;
                StampItem(project, link);
            }

            if (links.Count > 0)
            {
                SaveProject(project);
                SyncAgentManifest(project);
            }
        }
    }

    private static bool SameId(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // ---- Folders of projects ----

    /// <summary>The folder of the project. Makes one, named after the project, when it has none.</summary>
    private string EnsureFolder(LibraryProject project)
    {
        string? folder = FolderOf(project);
        if (folder is null)
        {
            folder = UniqueFolder(_root, project.Name);
            project.WorkspaceRootPath = folder;
            project.Name = Path.GetFileName(folder);
        }

        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The project of the library folder itself, for documents that are not in a subfolder.</summary>
    public LibraryProject EnsureRootProject()
    {
        EnsureInitialized();
        lock (_lock)
        {
            return LoadProjectsUnlocked().FirstOrDefault(p => FolderOf(p) is { } folder && SamePath(folder, _root))
                ?? NewFolderProject(_root, LoadProjectsUnlocked());
        }
    }

    private LibraryProject NewFolderProject(string folder, IReadOnlyCollection<LibraryProject> known)
    {
        // A folder inside a private folder is private as well.
        var parent = known
            .Where(p => FolderOf(p) is { } other && !SamePath(other, _root) && IsInside(folder, other))
            .OrderByDescending(p => p.WorkspaceRootPath!.Length)
            .FirstOrDefault();
        var now = DateTimeOffset.UtcNow;
        var project = new LibraryProject
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)),
            CreatedUtc = now,
            UpdatedUtc = now,
            WorkspaceRootPath = folder,
            Sharing = parent?.Sharing ?? ProjectSharing.Shared,
        };
        SaveProject(project);
        AddToIndex(project.Id);
        AppendProvenance(project, new ProvenanceEvent { Utc = now, Op = "project-create", Note = "folder found on disk" });
        SyncAgentManifest(project);
        return project;
    }

    private void AddToIndex(string projectId)
    {
        var index = LoadIndex();
        if (!index.ProjectIds.Contains(projectId, StringComparer.OrdinalIgnoreCase))
        {
            index.ProjectIds.Add(projectId);
            SaveIndex(index);
        }
    }

    /// <summary>All folders of the library with their parents first. Skips hidden folders and those of Folio itself.</summary>
    public IReadOnlyList<string> ListFolders()
    {
        var folders = new List<string>();
        void Visit(string parent)
        {
            foreach (string folder in Directory.GetDirectories(parent).OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase))
            {
                string name = Path.GetFileName(folder);
                if ((SamePath(parent, _root) && SystemFolders.Contains(name)) || IsHidden(folder))
                {
                    continue;
                }

                if (name.EndsWith("_images", StringComparison.OrdinalIgnoreCase))
                {
                    // Figures that belong to a document beside this folder.
                    continue;
                }

                folders.Add(folder);
                Visit(folder);
            }
        }

        if (Directory.Exists(_root))
        {
            Visit(_root);
        }

        return folders;
    }

    private static bool IsHidden(string path)
    {
        var attributes = File.GetAttributes(path);
        return Path.GetFileName(path).StartsWith('.') ||
               (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) switch
               {
                   0 => false,
                   // OneDrive marks its files as reparse points; only a linked folder is a different place.
                   FileAttributes.ReparsePoint => Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is not null,
                   _ => true,
               };
    }

    private static List<FileInfo> VisibleFiles(string folder) =>
        new DirectoryInfo(folder).GetFiles()
            .Where(f => !CompanionFiles.Contains(f.Name) &&
                        !f.Name.StartsWith("~$", StringComparison.Ordinal) &&
                        !f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                        !IsHidden(f.FullName))
            .ToList();

    /// <summary>Documents in the folder that have no text in Folio yet: PDF and Word files, and files it cannot read.</summary>
    public IReadOnlyList<string> ListUnreadFiles(LibraryProject project)
    {
        if (FolderOf(project) is not { } folder || !Directory.Exists(folder))
        {
            return [];
        }

        var known = project.Items.Select(i => i.FileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return VisibleFiles(folder).Select(f => f.FullName).Where(f => !known.Contains(Path.GetFileName(f))).ToList();
    }

    /// <summary>
    /// Stores a document with the text that Folio read from it. The document is copied into the project
    /// folder when it is not there yet.
    /// </summary>
    public LibraryAddResult AddDocument(
        string projectId,
        string path,
        string markdown,
        Folio.App.Ingest.ImportedAssets? assets = null)
    {
        SyncFolders();
        lock (_lock)
        {
            var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
            string folder = EnsureFolder(project);
            string document = Path.GetFullPath(path);
            if (!SamePath(Path.GetDirectoryName(document)!, folder))
            {
                // The same document again is not a second copy.
                string hash = HashFile(document);
                string? present = VisibleFiles(folder)
                    .FirstOrDefault(f => f.Length == new FileInfo(document).Length && HashFile(f.FullName) == hash)?.FullName;
                if (present is null)
                {
                    present = Path.Combine(folder, UniqueFileName(folder, Path.GetFileName(document)));
                    File.Copy(document, present);
                }

                document = present;
            }

            string name = Path.GetFileName(document);
            if (project.Items.FirstOrDefault(i => string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase)) is { } known)
            {
                return new LibraryAddResult(known, project.Id, Reused: true, Linked: false);
            }

            return AddMarkdownItemDetailed(
                projectId,
                Path.GetFileNameWithoutExtension(document),
                markdown,
                LibraryItemKind.Source,
                sourceHint: document,
                createdBy: LibraryCreatedBy.Ingest,
                assets: IsMarkdownFile(name) ? null : assets,
                keepOwnCopy: true);
        }
    }

    /// <summary>Makes a folder inside another folder of the library.</summary>
    public LibraryProject CreateProjectIn(string parentFolder, string name)
    {
        string parent = Path.GetFullPath(parentFolder);
        if (!IsInside(parent, _root))
        {
            throw new InvalidOperationException("This folder is not in the library.");
        }

        return CreateProject(name, workspaceRootPath: UniqueFolder(parent, name));
    }

    public void RenameUnreadFile(string path, string newName)
    {
        string folder = Path.GetDirectoryName(path)!;
        string extension = Path.GetExtension(path);
        string name = newName.Trim();
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^extension.Length];
        }

        string wanted = SafeName(name) + extension;
        if (string.Equals(wanted, Path.GetFileName(path), StringComparison.Ordinal))
        {
            return;
        }

        File.Move(path, Path.Combine(folder, SameId(wanted, Path.GetFileName(path)) ? wanted : UniqueFileName(folder, wanted)));
    }

    public void MoveUnreadFile(string path, string targetProjectId)
    {
        var target = GetProject(targetProjectId) ?? throw new InvalidOperationException("Project not found.");
        string folder = EnsureFolder(target);
        File.Move(path, Path.Combine(folder, UniqueFileName(folder, Path.GetFileName(path))));
    }

    /// <summary>True for paths in Folio's own folders and for its own files between the documents.</summary>
    public bool IsOwnFile(string path)
    {
        string relative = Path.GetRelativePath(_root, path);
        string name = Path.GetFileName(path);
        return SystemFolders.Contains(relative.Split(Path.DirectorySeparatorChar)[0]) ||
               CompanionFiles.Contains(name) ||
               name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gives an item and its document a new name.</summary>
    public LibraryItem RenameItem(string projectId, string itemId, string newName)
    {
        SyncFolders();
        lock (_lock)
        {
            var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
            var item = project.Items.FirstOrDefault(i => SameId(i.Id, itemId))
                ?? throw new InvalidOperationException("Library item not found.");
            string title = SanitizeTitle(newName.Trim());
            if (item.FileName is { } file && title.EndsWith(Path.GetExtension(file), StringComparison.OrdinalIgnoreCase))
            {
                title = title[..^Path.GetExtension(file).Length].TrimEnd();
            }

            if (title.Length == 0)
            {
                return item;
            }

            RenameDocument(project, item, title);
            item.Title = title;
            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            SyncAgentManifest(project);
            return item;
        }
    }

    // ---- Reading changes from disk ----

    /// <summary>
    /// Brings Folio's records in line with the folders: new, changed, renamed, moved and removed documents
    /// and folders. Returns true when something was different.
    /// </summary>
    public bool SyncFolders()
    {
        if (Monitor.IsEntered(_lock))
        {
            // Another change is halfway. It has loaded its project and must not see it replaced.
            return false;
        }

        EnsureInitialized();
        return RunSync();
    }

    private void SyncIfDue()
    {
        if (Monitor.IsEntered(_lock))
        {
            return;
        }

        long now = Environment.TickCount64;
        if (LastSync.TryGetValue(_root, out long last) && now - last < SyncInterval.TotalMilliseconds)
        {
            return;
        }

        RunSync();
    }

    private bool RunSync()
    {
        lock (_lock)
        {
            LastSync[_root] = Environment.TickCount64;
            try
            {
                return SyncFoldersUnlocked();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read now is read the next time. Nothing is taken for removed.
                CrashLog.Write("LibraryStore.SyncFolders", ex);
                return false;
            }
            finally
            {
                LastSync[_root] = Environment.TickCount64;
            }
        }
    }

    private bool SyncFoldersUnlocked()
    {
        if (!Directory.Exists(_root))
        {
            return false;
        }

        var projects = LoadProjectsUnlocked(includeMissing: true).OrderBy(p => p.CreatedUtc).ToList();
        var dirty = new HashSet<LibraryProject>();
        MatchFolders(projects, dirty);

        var present = projects.Where(p => p.FolderMissingUtc is null).ToList();
        foreach (var project in present)
        {
            PlaceStoredTexts(project, dirty);
        }

        MatchFiles(projects, present, dirty);

        foreach (var project in dirty)
        {
            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            if (project.FolderMissingUtc is null)
            {
                SyncAgentManifest(project);
            }
        }

        return dirty.Count > 0;
    }

    private void MatchFolders(List<LibraryProject> projects, HashSet<LibraryProject> dirty)
    {
        var folders = ListFolders().ToList();
        if (VisibleFiles(_root).Count > 0 || projects.Any(p => FolderOf(p) is { } f && SamePath(f, _root)))
        {
            folders.Insert(0, _root);
        }

        var claimed = new Dictionary<string, LibraryProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
        {
            if (FolderOf(project) is not { } folder)
            {
                continue;
            }

            string key = Path.TrimEndingDirectorySeparator(folder);
            if (!IsInside(key, _root))
            {
                continue;
            }

            if (claimed.ContainsKey(key))
            {
                // Two projects cannot be one folder. The later one gets its own.
                project.WorkspaceRootPath = null;
                dirty.Add(project);
            }
            else if (folders.Any(f => SamePath(f, key)))
            {
                claimed[key] = project;
            }
        }

        foreach (string folder in folders.Where(f => !claimed.ContainsKey(Path.TrimEndingDirectorySeparator(f))))
        {
            // A renamed or moved folder still carries its marker.
            string? id = ReadMarker(folder);
            var project = id is null ? null : projects.FirstOrDefault(p => SameId(p.Id, id) && !claimed.ContainsValue(p));
            if (project is null)
            {
                if (id is not null && projects.All(p => !SameId(p.Id, id)) && Directory.Exists(ProjectDirectory(id)))
                {
                    // Its record cannot be read right now. A second project for this folder would only be wrong.
                    continue;
                }

                project = NewFolderProject(folder, projects);
                projects.Add(project);
            }
            else
            {
                string? old = FolderOf(project);
                foreach (var item in project.Items.Where(i => i.FileName is not null && old is not null))
                {
                    RepointHint(item, Path.Combine(old!, item.FileName!), Path.Combine(folder, item.FileName!));
                }

                project.WorkspaceRootPath = folder;
            }

            claimed[Path.TrimEndingDirectorySeparator(folder)] = project;
            dirty.Add(project);
        }

        foreach (var project in projects)
        {
            if (claimed.ContainsValue(project))
            {
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project.WorkspaceRootPath!));
                if (!string.Equals(project.Name, name, StringComparison.Ordinal))
                {
                    if (string.IsNullOrWhiteSpace(project.Description))
                    {
                        project.Description = "Earlier name in Folio: " + project.Name;
                    }

                    project.Name = name;
                    dirty.Add(project);
                }

                if (project.FolderMissingUtc is not null)
                {
                    project.FolderMissingUtc = null;
                    dirty.Add(project);
                }

                continue;
            }

            bool hasStoredText = project.Items.Any(i => i.FileName is null && File.Exists(RecordTextPath(project.Id, i.Id)));
            string? path = FolderOf(project);
            if (path is not null && !IsInside(path, _root))
            {
                // Earlier versions could link a folder elsewhere. Its files stay there; the library has its own folder.
                if (string.IsNullOrWhiteSpace(project.Description))
                {
                    project.Description = "Was linked to " + path;
                }

                project.WorkspaceRootPath = null;
                path = null;
            }

            if (path is null || hasStoredText)
            {
                EnsureFolder(project);
                project.FolderMissingUtc = null;
                dirty.Add(project);
            }
            else if (project.FolderMissingUtc is null)
            {
                project.FolderMissingUtc = DateTimeOffset.UtcNow;
                dirty.Add(project);
            }
        }
    }

    /// <summary>Moves texts that an earlier version kept under an id to a document with a normal name.</summary>
    private void PlaceStoredTexts(LibraryProject project, HashSet<LibraryProject> dirty)
    {
        foreach (var item in project.Items.Where(i => i.FileName is null))
        {
            string stored = RecordTextPath(project.Id, item.Id);
            if (!File.Exists(stored))
            {
                continue;
            }

            string storedImages = Path.Combine(Path.GetDirectoryName(stored)!, SanitizeId(item.Id) + "_images");
            string text = item.IsLink ? SafeRead(project.Id, item.Id) : File.ReadAllText(stored);
            if (!TryAdoptDocument(project, item, text))
            {
                WriteNewDocument(project, item, text);
                var shown = item.ChangedUtc ?? item.CreatedUtc;
                if (shown.Year > 1980 && shown <= DateTimeOffset.UtcNow)
                {
                    File.SetLastWriteTimeUtc(ItemTextPath(project, item), shown.UtcDateTime);
                    StampItem(project, item);
                }
            }

            if (IsMarkdownFile(item.FileName))
            {
                if (Directory.Exists(storedImages))
                {
                    string images = ItemImagesPath(project, item);
                    CopyDirectory(storedImages, images);
                    Hide(images);
                    Directory.Delete(storedImages, recursive: true);
                }

                item.ContentHash = LibraryContentIdentity.Hash(text);
                File.Delete(stored);
            }

            // Saved at once, so an interruption never leaves a document that no item knows.
            SaveProject(project);
            dirty.Add(project);
        }
    }

    private sealed record FreshFile(LibraryProject Project, FileInfo File);

    private void MatchFiles(List<LibraryProject> all, List<LibraryProject> present, HashSet<LibraryProject> dirty)
    {
        var fresh = new List<FreshFile>();
        foreach (var project in present)
        {
            var files = VisibleFiles(project.WorkspaceRootPath!).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var item in project.Items.Where(i => i.FileName is not null).ToList())
            {
                if (!files.Remove(item.FileName!, out var file))
                {
                    // A document that the reader hid is still there.
                    if (!File.Exists(Path.Combine(project.WorkspaceRootPath!, item.FileName!)))
                    {
                        SetMissing(project, item);
                        dirty.Add(project);
                    }

                    continue;
                }

                if (item.FileTicks != file.LastWriteTimeUtc.Ticks || item.FileLength != file.Length)
                {
                    TryFile(file, () =>
                    {
                        ReadChangedFile(project, item, file, present, dirty);
                        dirty.Add(project);
                    });
                }
            }

            fresh.AddRange(files.Values.Select(f => new FreshFile(project, f)));
        }

        foreach (var file in fresh)
        {
            TryFile(file.File, () => ReadNewFile(file, all, dirty));
        }

        foreach (var project in all)
        {
            foreach (var old in project.MissingItems.Where(i => i.MissingUtc < DateTimeOffset.UtcNow.AddDays(-KeepMissingDays)).ToList())
            {
                project.MissingItems.Remove(old);
                DeleteRecordText(project, old);
                dirty.Add(project);
            }
        }
    }

    /// <summary>A file that another program holds is read at the next look.</summary>
    private static void TryFile(FileInfo file, Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Library file is busy: " + file.FullName, ex);
        }
    }

    /// <summary>
    /// The document is gone. Its record is kept for a while, so the item keeps its id and links when the
    /// document turns up under another name or in another folder.
    /// </summary>
    private static void SetMissing(LibraryProject project, LibraryItem item)
    {
        project.Items.Remove(item);
        item.MissingUtc = DateTimeOffset.UtcNow;
        project.MissingItems.Add(item);
    }

    private void ReadChangedFile(
        LibraryProject project,
        LibraryItem item,
        FileInfo file,
        List<LibraryProject> projects,
        HashSet<LibraryProject> dirty)
    {
        if (!IsMarkdownFile(file.Name))
        {
            string fileHash = HashFile(file.FullName);
            if (item.FileHash is not null && item.FileHash != fileHash)
            {
                // Another PDF under the same name: the stored text no longer belongs to it.
                SetMissing(project, item);
                return;
            }

            item.FileHash = fileHash;
            StampItem(project, item);
            return;
        }

        string text = ReadShared(file.FullName);
        string hash = LibraryContentIdentity.Hash(text);
        if (!SameId(item.ContentHash, hash))
        {
            // Changed in another program. A linked copy with its own text is a document of its own from now on.
            item.LinkedProjectId = null;
            item.LinkedItemId = null;
            string? before = item.ContentHash;
            SetText(item, text, hash);
            item.ChangedUtc = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            foreach (var other in projects)
            {
                foreach (var link in other.Items.Where(i => i.IsLink && SameId(i.LinkedItemId, item.Id)))
                {
                    string copy = ItemTextPath(other, link);
                    if (File.Exists(copy) && SameId(LibraryContentIdentity.Hash(ReadShared(copy)), before))
                    {
                        AtomicFile.WriteAllText(copy, text);
                        SetText(link, text, hash);
                        StampItem(other, link);
                        dirty.Add(other);
                    }
                }
            }

            AppendProvenance(project, new ProvenanceEvent
            {
                Utc = DateTimeOffset.UtcNow, Op = "update", ItemId = item.Id, Title = item.Title, Kind = item.Kind,
                Chars = item.CharCount, Note = "changed on disk",
            });
        }

        StampItem(project, item);
    }

    private static void SetText(LibraryItem item, string text, string hash)
    {
        item.ContentHash = hash;
        item.CharCount = text.Length;
        item.Blurb = ProjectAgentSync.MakeBlurb(text);
    }

    private void ReadNewFile(FreshFile fresh, List<LibraryProject> all, HashSet<LibraryProject> dirty)
    {
        var (project, file) = fresh;
        bool markdown = IsMarkdownFile(file.Name);
        if (!markdown && !IsImportableFile(file.Name))
        {
            return;
        }

        string text = markdown ? ReadShared(file.FullName) : string.Empty;
        string? hash = markdown ? LibraryContentIdentity.Hash(text) : null;

        var lost = all
            .SelectMany(p => p.MissingItems.Select(i => (Project: p, Item: i))
                .Concat(p.FolderMissingUtc is null ? [] : p.Items.Select(i => (Project: p, Item: i))))
            .Where(x => x.Item.FileName is not null && IsMarkdownFile(x.Item.FileName) == markdown)
            .ToList();
        bool SamePlace((LibraryProject Project, LibraryItem Item) x) =>
            x.Project == project && string.Equals(x.Item.FileName, file.Name, StringComparison.OrdinalIgnoreCase);
        string? documentHash = null;
        bool SameDocument(LibraryItem item) => markdown
            ? !string.IsNullOrWhiteSpace(text) && SameId(item.ContentHash, hash)
            : item.FileLength == file.Length && item.FileHash == (documentHash ??= HashFile(file.FullName));

        // The same text elsewhere is a move or a new name. The same name with other text is a document that came back.
        var match = lost.Where(x => SameDocument(x.Item)).OrderByDescending(SamePlace).FirstOrDefault();
        if (match.Item is null && markdown)
        {
            match = lost.FirstOrDefault(SamePlace);
        }

        if (match.Item is { } known)
        {
            TakeBack(match.Project, known, project, file, all, dirty);
            if (markdown && !SameId(known.ContentHash, hash))
            {
                known.ChangedUtc = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
                known.LinkedProjectId = null;
                known.LinkedItemId = null;
                SetText(known, text, hash!);
            }

            return;
        }

        if (!markdown)
        {
            // Reading a PDF takes time and may need OCR, so it waits until the reader asks for it.
            return;
        }

        var written = file.LastWriteTimeUtc < file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc;
        var item = new LibraryItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = SanitizeTitle(Path.GetFileNameWithoutExtension(file.Name)),
            Kind = LibraryItemKind.Source,
            CreatedUtc = new DateTimeOffset(written, TimeSpan.Zero),
            SourceHint = file.FullName,
            CreatedBy = LibraryCreatedBy.User,
            FileName = file.Name,
        };
        SetText(item, text, hash!);
        StampItem(project, item);
        project.Items.Add(item);
        dirty.Add(project);
        AppendProvenance(project, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow, Op = "add", ItemId = item.Id, Title = item.Title, Kind = item.Kind,
            SourceHint = item.SourceHint, CreatedBy = item.CreatedBy, Chars = item.CharCount, Note = "found in the folder",
        });
    }

    /// <summary>Puts a known item back at the place where its document is now.</summary>
    private void TakeBack(
        LibraryProject from,
        LibraryItem item,
        LibraryProject to,
        FileInfo file,
        List<LibraryProject> all,
        HashSet<LibraryProject> dirty)
    {
        string? oldPath = GetDocumentPath(from, item);
        string oldImages = ItemImagesPath(from, item);
        string oldRecord = RecordTextPath(from.Id, item.Id);
        from.MissingItems.Remove(item);
        from.Items.Remove(item);
        item.MissingUtc = null;
        if (!string.Equals(item.FileName, file.Name, StringComparison.Ordinal))
        {
            item.Title = SanitizeTitle(Path.GetFileNameWithoutExtension(file.Name));
            item.FileName = file.Name;
        }

        RepointHint(item, oldPath, file.FullName);
        to.Items.Add(item);
        StampItem(to, item);
        dirty.Add(from);
        dirty.Add(to);
        if (from != to)
        {
            if (File.Exists(oldRecord) && !IsMarkdownFile(item.FileName))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RecordTextPath(to.Id, item.Id))!);
                File.Move(oldRecord, RecordTextPath(to.Id, item.Id), overwrite: true);
            }

            string newImages = ItemImagesPath(to, item);
            if (Directory.Exists(oldImages) && !Directory.Exists(newImages))
            {
                Directory.Move(oldImages, newImages);
            }

            foreach (var project in all)
            {
                foreach (var link in project.Items.Where(i => i.IsLink && SameId(i.LinkedItemId, item.Id)))
                {
                    link.LinkedProjectId = to.Id;
                    dirty.Add(project);
                }
            }
        }

        AppendProvenance(to, new ProvenanceEvent
        {
            Utc = DateTimeOffset.UtcNow, Op = "move", ItemId = item.Id, Title = item.Title, Kind = item.Kind,
            Note = "found on disk; was " + (oldPath ?? "unknown"),
        });
    }

    // ---- Companion files and the move from earlier versions ----

    private static string? ReadMarker(string folder)
    {
        string path = Path.Combine(folder, MarkerFileName);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var json = JsonDocument.Parse(File.ReadAllText(path));
            return json.RootElement.TryGetProperty("projectId", out var id) ? id.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Folio's own files do not belong between the documents, so Explorer does not show them.</summary>
    private static void Hide(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Hidden) == 0)
            {
                File.SetAttributes(path, attributes | FileAttributes.Hidden);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the looks of the folder suffer.
        }
    }

    private void HideOwnFolders()
    {
        foreach (string name in SystemFolders)
        {
            string folder = Path.Combine(_root, name);
            if (Directory.Exists(folder))
            {
                Hide(folder);
            }
        }
    }

    /// <summary>
    /// Earlier versions kept records and texts in "projects\{id}", between the reader's own folders. They move
    /// to the hidden folder, after a full copy went to ".folio\backups".
    /// </summary>
    private void MoveOldRecordsUnlocked()
    {
        string oldProjects = Path.Combine(_root, "projects");
        string oldIndex = Path.Combine(_root, "library.json");
        var records = Directory.Exists(oldProjects)
            ? Directory.GetDirectories(oldProjects).Where(IsOldRecord).ToList()
            : [];
        if (records.Count == 0 && !File.Exists(oldIndex))
        {
            return;
        }

        string backup = Path.Combine(RecordsDirectory, "backups", TrashStamp() + "-before-folders");
        Directory.CreateDirectory(backup);
        foreach (string name in new[] { "library.json", "library.json.bak" })
        {
            if (File.Exists(Path.Combine(_root, name)))
            {
                File.Copy(Path.Combine(_root, name), Path.Combine(backup, name), overwrite: true);
            }
        }

        foreach (string record in records)
        {
            CopyDirectory(record, Path.Combine(backup, "projects", Path.GetFileName(record)));
        }

        Directory.CreateDirectory(ProjectsDirectory);
        foreach (string record in records)
        {
            string target = Path.Combine(ProjectsDirectory, Path.GetFileName(record));
            if (!Directory.Exists(target))
            {
                Directory.Move(record, target);
            }
        }

        if (File.Exists(oldIndex))
        {
            if (!File.Exists(IndexPath))
            {
                File.Move(oldIndex, IndexPath);
            }
            else
            {
                File.Delete(oldIndex);
            }
        }

        File.Delete(oldIndex + AtomicFile.BackupSuffix);
        if (Directory.Exists(oldProjects) && !Directory.EnumerateFileSystemEntries(oldProjects).Any())
        {
            Directory.Delete(oldProjects);
        }
    }

    private static bool IsOldRecord(string folder)
    {
        string json = Path.Combine(folder, "project.json");
        if (Guid.TryParseExact(Path.GetFileName(folder), "N", out _) &&
            (File.Exists(json) || File.Exists(json + AtomicFile.BackupSuffix)))
        {
            return true;
        }

        return File.Exists(json) &&
               ReadJson<LibraryProject>(json, out _) is { } project &&
               SameId(SanitizeId(project.Id), Path.GetFileName(folder));
    }
}
