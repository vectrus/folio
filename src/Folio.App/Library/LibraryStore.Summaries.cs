using System.IO;

namespace Folio.App.Library;

/// <summary>
/// What a summary was made from: the library item, when the document is in the library, and the text as it
/// was then. That can differ from the library, when the tab had unsaved changes.
/// </summary>
public sealed record SummaryOrigin(LibraryItemRef? Source, string TextHash)
{
    /// <summary>
    /// Looks for the item in the tab, else the item of this file, else an item with exactly this text. A title
    /// is not enough.
    /// </summary>
    public static SummaryOrigin Find(LibraryStore store, LibraryItemRef? item, string? file, string markdown)
    {
        string hash = LibraryContentIdentity.Hash(markdown);
        if (item is not null && LibraryItemSaver.Resolve(store, item) is { } known)
        {
            return new SummaryOrigin(known, hash);
        }

        foreach (var project in store.ListProjects())
        {
            if (project.Items.FirstOrDefault(i => store.IsSourceOf(project, i, file)) is { } own)
            {
                return new SummaryOrigin(new LibraryItemRef(project.Id, own.Id), hash);
            }
        }

        return new SummaryOrigin(
            store.FindSameContent(markdown) is { } same ? new LibraryItemRef(same.Project.Id, same.Item.Id) : null, hash);
    }

    /// <summary>As <see cref="Find"/>, but a summary is worth more than its link to the document.</summary>
    public static SummaryOrigin FindOrUnknown(LibraryItemRef? item, string? file, string markdown)
    {
        try
        {
            return Find(LibraryStore.FromSettings(), item, file, markdown);
        }
        catch (Exception ex)
        {
            CrashLog.Write("SummaryOrigin.Find", ex);
            return new SummaryOrigin(null, LibraryContentIdentity.Hash(markdown));
        }
    }
}

public sealed partial class LibraryStore
{
    /// <summary>
    /// Records that an item is a summary, and of which text. A new file in a library folder is first seen as
    /// a document of the reader's own, so this runs after saving. A kind or source that someone chose stays.
    /// </summary>
    public void RecordSummary(string itemId, SummaryOrigin origin)
    {
        try
        {
            RecordSummaryCore(itemId, origin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The summary itself is saved already.
            CrashLog.Write("LibraryStore.RecordSummary", ex);
        }
    }

    private void RecordSummaryCore(string itemId, SummaryOrigin origin)
    {
        lock (_lock)
        {
            if (LibraryItemSaver.Resolve(this, new LibraryItemRef(string.Empty, itemId)) is not { } place ||
                GetProject(place.ProjectId) is not { } project ||
                project.Items.FirstOrDefault(i => SameId(i.Id, itemId)) is not { } item ||
                SameId(origin.Source?.ItemId, itemId))
            {
                return;
            }

            if (item is { Kind: LibraryItemKind.Source, CreatedBy: null or LibraryCreatedBy.User, DerivedFromItemIds.Count: 0 })
            {
                item.Kind = LibraryItemKind.Summarize;
                item.CreatedBy = LibraryCreatedBy.Summarize;
                if (origin.Source is { } source)
                {
                    item.DerivedFromItemIds.Add(source.ItemId);
                }
            }

            if (origin.Source is { } from && item.DerivedFromItemIds.Contains(from.ItemId, StringComparer.OrdinalIgnoreCase))
            {
                item.SourceHashes ??= [];
                item.SourceHashes[from.ItemId] = origin.TextHash;
            }

            project.UpdatedUtc = DateTimeOffset.UtcNow;
            SaveProject(project);
            AppendProvenance(project, new ProvenanceEvent
            {
                Utc = DateTimeOffset.UtcNow,
                Op = "summary-of",
                ItemId = item.Id,
                Title = item.Title,
                Kind = item.Kind,
                CreatedBy = item.CreatedBy,
                DerivedFrom = item.DerivedFromItemIds.Count > 0 ? item.DerivedFromItemIds : null,
            });
            SyncAgentManifest(project);
            string text = ReadItemMarkdown(project.Id, item.Id);
            TrySyncMemory(() => GeometricMemoryStore.ForLibrary(this).IndexItem(project, item, text));
        }
    }
}
