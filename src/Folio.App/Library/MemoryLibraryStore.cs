namespace Folio.App.Library;

/// <summary>
/// Library project that stores notes, books, and links for geometric memory.
/// Adding an item indexes it so Research and Blog can search it later.
/// </summary>
public sealed class MemoryLibraryStore
{
    public const string ProjectRole = "geometric-memory";
    public const string DefaultProjectName = "Geometric memory";
    public const string DefaultProjectDescription =
        "Notes, books, and links stored so Research and Blog can search geometric memory.";
    public const string EmptyBodyRefusal = "Add some text, a book, or a link first.";

    private readonly LibraryStore _store;

    public MemoryLibraryStore(LibraryStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public static MemoryLibraryStore FromSettings(AppSettings? settings = null) =>
        new(LibraryStore.FromSettings(settings));

    public LibraryStore Library => _store;

    public bool LastSaveRestoredHidden { get; private set; }

    public static string? RefuseIfEmpty(string? body) =>
        string.IsNullOrWhiteSpace(body) ? EmptyBodyRefusal : null;

    public LibraryProject? FindProject()
    {
        var projects = _store.ListProjects();
        var byRole = projects.FirstOrDefault(p =>
            string.Equals(p.Role, ProjectRole, StringComparison.OrdinalIgnoreCase));
        if (byRole is not null)
        {
            return byRole;
        }

        return projects.FirstOrDefault(p =>
            string.Equals(p.Name, DefaultProjectName, StringComparison.OrdinalIgnoreCase));
    }

    public LibraryProject EnsureProject()
    {
        var existing = FindProject();
        if (existing is not null)
        {
            if (!string.Equals(existing.Role, ProjectRole, StringComparison.OrdinalIgnoreCase))
            {
                _store.SetProjectRole(existing.Id, ProjectRole);
                existing = _store.GetProject(existing.Id) ?? existing;
            }

            return existing;
        }

        return _store.CreateProject(
            DefaultProjectName,
            description: DefaultProjectDescription,
            role: ProjectRole);
    }

    public LibraryItem Save(
        string title,
        string markdown,
        LibraryItemKind kind = LibraryItemKind.Source,
        string? sourceHint = null,
        bool restoreHidden = true)
    {
        string? refuse = RefuseIfEmpty(markdown);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        LastSaveRestoredHidden = false;
        var project = EnsureProject();
        string body = markdown.Trim();
        var existing = _store.FindSameContent(body);
        if (existing is not null)
        {
            if (restoreHidden && existing.Value.Item.HiddenFromMemory)
            {
                _store.RestoreToMemory(existing.Value.Project.Id, existing.Value.Item.Id);
                existing.Value.Item.HiddenFromMemory = false;
                LastSaveRestoredHidden = true;
            }

            return existing.Value.Item;
        }

        // Text that changed at the same source replaces the earlier version, which goes to the trash.
        var saved = _store.AddMarkdownItem(
            project.Id,
            string.IsNullOrWhiteSpace(title) ? "Untitled memory" : title.Trim(),
            body,
            kind,
            sourceHint: sourceHint,
            createdBy: LibraryCreatedBy.Memory);
        if (restoreHidden && saved.HiddenFromMemory)
        {
            _store.RestoreToMemory(project.Id, saved.Id);
            saved.HiddenFromMemory = false;
            LastSaveRestoredHidden = true;
        }

        return saved;
    }
}
