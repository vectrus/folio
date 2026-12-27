using System.IO;

namespace Folio.App.Library;

/// <summary>The library item that a tab shows, so Save can put changes back where they came from.</summary>
public sealed record LibraryItemRef(string ProjectId, string ItemId);

/// <summary>Saves an edited library item over the stored one, and over its Markdown file when it has one.</summary>
public static class LibraryItemSaver
{
    /// <summary>
    /// The item's own Markdown file, if it still exists. <paramref name="changedOutside"/> is true when
    /// that file no longer holds the text that the library has.
    /// </summary>
    public static string? FindOwnFile(LibraryStore store, LibraryItemRef target, out bool changedOutside)
    {
        changedOutside = false;
        target = Resolve(store, target) ?? target;
        LibraryItem? item = Find(store, target);
        LibraryProject? project = item is null ? null : store.GetProject(target.ProjectId);
        if (project is not null && item is not null &&
            store.GetDocumentPath(project, item) is { } own &&
            LibraryStore.IsMarkdownFile(own) &&
            (LibraryContentIdentity.HintsMatch(item.SourceHint, own) || item.SourceHint is null))
        {
            // The item is this file, so saving the item saves the file.
            changedOutside = File.Exists(own) && !LibraryContentIdentity.HasHash(File.ReadAllText(own), item.ContentHash);
            return File.Exists(own) ? own : null;
        }

        string? path = item?.SourceHint;
        if (path is null ||
            !Path.IsPathFullyQualified(path) ||
            !(path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
              path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase)) ||
            !File.Exists(path))
        {
            return null;
        }

        changedOutside = !LibraryContentIdentity.SameContent(
            File.ReadAllText(path),
            store.ReadItemMarkdown(target.ProjectId, target.ItemId));
        return path;
    }

    /// <summary>True when the stored text is no longer the text that was opened.</summary>
    public static bool ChangedSince(LibraryStore store, LibraryItemRef target, string openedText)
    {
        target = Resolve(store, target) ?? target;
        try
        {
            return !LibraryContentIdentity.SameContent(store.ReadItemMarkdown(target.ProjectId, target.ItemId), openedText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool Exists(LibraryStore store, LibraryItemRef target) => Resolve(store, target) is not null;

    /// <summary>Where the item is now. It keeps its id when it moves to another project.</summary>
    public static LibraryItemRef? Resolve(LibraryStore store, LibraryItemRef target)
    {
        if (Find(store, target) is not null)
        {
            return target;
        }

        return store.ListProjects()
            .Where(p => p.Items.Any(i => !i.IsLink && string.Equals(i.Id, target.ItemId, StringComparison.OrdinalIgnoreCase)))
            .Select(p => new LibraryItemRef(p.Id, target.ItemId))
            .FirstOrDefault();
    }

    /// <summary>Overwrites the item. The replaced text goes to the trash.</summary>
    public static void Save(LibraryStore store, LibraryItemRef target, string markdown, string? alsoToFile = null)
    {
        target = Resolve(store, target) ?? target;
        LibraryItem item = Find(store, target)
            ?? throw new InvalidOperationException("This item is no longer in the library.");
        string own = store.GetItemTextPath(target.ProjectId, target.ItemId);
        if (alsoToFile is not null && !LibraryContentIdentity.HintsMatch(alsoToFile, own))
        {
            AtomicFile.WriteAllText(alsoToFile, markdown);
        }

        store.UpdateMarkdownItem(target.ProjectId, target.ItemId, item.Title, markdown);
    }

    /// <summary>Null for an empty project id as well: older notes name their sources by item id only.</summary>
    private static LibraryItem? Find(LibraryStore store, LibraryItemRef target) =>
        string.IsNullOrWhiteSpace(target.ProjectId) ? null
        : store.GetProject(target.ProjectId)?.Items.FirstOrDefault(i =>
            string.Equals(i.Id, target.ItemId, StringComparison.OrdinalIgnoreCase));
}
