using System.IO;

namespace Folio.App.Library;

/// <summary>One folder in the tree of the library window. The tree has the shape of the folders on disk.</summary>
public sealed class LibraryFolderNode
{
    public required string Folder { get; init; }

    /// <summary>Null only for the library folder itself, while it holds no documents.</summary>
    public LibraryProject? Project { get; init; }

    public LibraryFolderNode? Parent { get; private set; }
    public List<LibraryFolderNode> Children { get; } = [];
    public int DocumentCount { get; private init; }
    public bool IsExpanded { get; set; } = true;
    public bool IsSelected { get; set; }

    public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder));
    public string CountLabel => DocumentCount == 0 ? string.Empty : DocumentCount.ToString();

    public static LibraryFolderNode Build(LibraryStore store, IReadOnlyList<LibraryProject> projects)
    {
        var byFolder = new Dictionary<string, LibraryProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects.Where(p => p.WorkspaceRootPath is not null))
        {
            byFolder.TryAdd(Path.TrimEndingDirectorySeparator(project.WorkspaceRootPath!), project);
        }

        LibraryFolderNode Node(string folder)
        {
            var project = byFolder.GetValueOrDefault(Path.TrimEndingDirectorySeparator(folder));
            return new LibraryFolderNode
            {
                Folder = folder,
                Project = project,
                DocumentCount = project is null
                    ? 0
                    : project.Items.Count(i => !i.IsCompanionCopy) + store.ListUnreadFiles(project).Count,
            };
        }

        var root = Node(Path.TrimEndingDirectorySeparator(store.Root));
        var nodes = new Dictionary<string, LibraryFolderNode>(StringComparer.OrdinalIgnoreCase) { [root.Folder] = root };
        foreach (string folder in store.ListFolders())
        {
            var node = Node(folder);
            node.Parent = nodes.GetValueOrDefault(Path.GetDirectoryName(folder)!, root);
            node.Parent.Children.Add(node);
            nodes[folder] = node;
        }

        return root;
    }
}
