using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Inbox for short notes that can later seed a blog draft.
/// Notes live as library items; saving does not call a model.
/// </summary>
public sealed class QuickNoteStore
{
    public const string ProjectRole = "article-ideas";
    public const string DefaultProjectName = "Article ideas";
    public const string DefaultProjectDescription =
        "Quick notes that can later be used as an idea for an article.";
    public const string EmptyNoteRefusal = "Type a note first.";

    private readonly LibraryStore _store;

    public QuickNoteStore(LibraryStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public static QuickNoteStore FromSettings(AppSettings? settings = null) =>
        new(LibraryStore.FromSettings(settings));

    public LibraryStore Library => _store;

    public static string? RefuseIfEmpty(string? body) =>
        string.IsNullOrWhiteSpace(body) ? EmptyNoteRefusal : null;

    public static string DeriveTitle(string? title, string? body)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            return title.Trim();
        }

        string text = body ?? string.Empty;
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = Regex.Replace(raw.Trim(), @"^#{1,6}\s*", string.Empty).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            return line.Length <= 80 ? line : line[..80].TrimEnd() + "…";
        }

        return "Untitled note";
    }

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

    public IReadOnlyList<QuickNoteRecord> ListNotes()
    {
        var project = FindProject();
        if (project is null)
        {
            return Array.Empty<QuickNoteRecord>();
        }

        var notes = new List<QuickNoteRecord>();
        foreach (var item in project.Items
                     .Where(i => i.Kind == LibraryItemKind.Note)
                     .OrderByDescending(i => i.CreatedUtc))
        {
            string body;
            try
            {
                body = _store.ReadItemMarkdown(project.Id, item.Id);
            }
            catch
            {
                body = string.Empty;
            }

            notes.Add(new QuickNoteRecord(project.Id, item, body));
        }

        return notes;
    }

    public QuickNoteRecord Save(string? title, string body, string? existingItemId = null)
    {
        string? refuse = RefuseIfEmpty(body);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        string trimmedBody = body.Trim();
        string resolvedTitle = DeriveTitle(title, trimmedBody);
        var project = EnsureProject();

        if (!string.IsNullOrWhiteSpace(existingItemId))
        {
            var current = project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, existingItemId, StringComparison.OrdinalIgnoreCase));
            if (current is not null)
            {
                var updated = _store.UpdateMarkdownItem(project.Id, current.Id, resolvedTitle, trimmedBody);
                return new QuickNoteRecord(project.Id, updated, trimmedBody);
            }
        }

        var item = _store.AddMarkdownItem(
            project.Id,
            resolvedTitle,
            trimmedBody,
            LibraryItemKind.Note,
            sourceHint: "quick-note",
            createdBy: LibraryCreatedBy.QuickNote);
        return new QuickNoteRecord(project.Id, item, trimmedBody);
    }

    public void Delete(string itemId)
    {
        var project = FindProject() ?? throw new InvalidOperationException("No article-ideas project yet.");
        _store.RemoveItem(project.Id, itemId);
    }
}

public sealed class QuickNoteRecord
{
    public QuickNoteRecord(string projectId, LibraryItem item, string body)
    {
        ProjectId = projectId;
        Item = item;
        Body = body ?? string.Empty;
    }

    public string ProjectId { get; }
    public LibraryItem Item { get; }
    public string Body { get; }
    public string Title => Item.Title;
    public string ItemId => Item.Id;

    public string DisplayLabel =>
        $"{Item.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {Item.Title}";
}
