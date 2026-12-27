namespace Folio.App.Library;

/// <summary>Ordered from good to bad, so the highest value describes the whole item.</summary>
public enum DerivedSourceState
{
    Current,

    /// <summary>Saved before Folio recorded the source text, or the source cannot be read.</summary>
    Unknown,
    Changed,
    Removed,
}

/// <summary>What happened to the sources of a summary, discussion, or article since it was saved.</summary>
public sealed record DerivedSourceStatus(IReadOnlyList<(DerivedSourceState State, string? Title)> Sources)
{
    public DerivedSourceState State => Sources.Max(s => s.State);

    /// <summary>Short text for a label, or null when there is nothing to say.</summary>
    public string? Label => State switch
    {
        DerivedSourceState.Removed => "source removed",
        DerivedSourceState.Changed => "source changed",
        DerivedSourceState.Unknown => "source changes unknown",
        _ => null,
    };

    /// <summary>For the user: names the sources.</summary>
    public string? Detail
    {
        get
        {
            var parts = new List<string>();
            var changed = Sources.Where(s => s.State == DerivedSourceState.Changed).Select(s => $"\"{s.Title}\"").ToList();
            if (changed.Count > 0)
            {
                parts.Add($"Changed since this was saved: {string.Join(", ", changed)}.");
            }

            int removed = Sources.Count(s => s.State == DerivedSourceState.Removed);
            if (removed > 0)
            {
                parts.Add(removed == 1
                    ? "A source is no longer in the library."
                    : $"{removed} sources are no longer in the library.");
            }

            var unknown = Sources.Where(s => s.State == DerivedSourceState.Unknown).Select(s => $"\"{s.Title}\"").ToList();
            if (unknown.Count > 0)
            {
                parts.Add($"Folio cannot tell whether this source changed: {string.Join(", ", unknown)}.");
            }

            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }

    /// <summary>For a model. Never names a source, because it may be in a private project.</summary>
    public string? PromptNote
    {
        get
        {
            var parts = new List<string>();
            void Count(DerivedSourceState state, string text)
            {
                int count = Sources.Count(s => s.State == state);
                if (count > 0)
                {
                    parts.Add($"{count} {text}");
                }
            }

            Count(DerivedSourceState.Changed, "changed since this was saved");
            Count(DerivedSourceState.Removed, "removed from the library");
            Count(DerivedSourceState.Unknown, "not known to be unchanged");
            return parts.Count == 0
                ? null
                : $"Sources: this was made from {Sources.Count} other item(s); {string.Join(", ", parts)}.";
        }
    }
}

/// <summary>Compares derived items with the text their sources have now. It only reads.</summary>
internal sealed class DerivedSources
{
    private readonly LibraryStore _library;
    private readonly Dictionary<string, (LibraryProject Project, LibraryItem Item)> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hashes = new(StringComparer.OrdinalIgnoreCase);

    public DerivedSources(LibraryStore library, IEnumerable<LibraryProject> projects)
    {
        _library = library;
        foreach (var project in projects)
        {
            foreach (var item in project.Items)
            {
                _items[item.Id] = (project, item);
                if (item.ContentHash is { } hash)
                {
                    _hashes.Add(hash);
                }
            }
        }
    }

    /// <summary>Null for an item that was not made from other items.</summary>
    public DerivedSourceStatus? StatusOf(string itemId)
    {
        if (Resolve(itemId) is not { } found || found.Item.DerivedFromItemIds is not { Count: > 0 } sources)
        {
            return null;
        }

        return new DerivedSourceStatus(sources.Select(id => StateOf(found.Item, id)).ToList());
    }

    private (DerivedSourceState State, string? Title) StateOf(LibraryItem derived, string sourceId)
    {
        string? savedHash = derived.SourceHashes?.GetValueOrDefault(sourceId);
        if (Resolve(sourceId) is not { } source)
        {
            // Deleting an item can leave the same text under another id, in a project that linked to it.
            return (savedHash is not null && _hashes.Contains(savedHash)
                ? DerivedSourceState.Current
                : DerivedSourceState.Removed, null);
        }

        string title = source.Item.Title;
        if (savedHash is null)
        {
            // Without the saved text, only a later change is certain.
            return (source.Item.ChangedUtc > derived.CreatedUtc
                ? DerivedSourceState.Changed
                : DerivedSourceState.Unknown, title);
        }

        string? now = _library.TryHashItemFile(source.Project.Id, source.Item.Id);
        return (now is null ? DerivedSourceState.Unknown
            : string.Equals(now, savedHash, StringComparison.OrdinalIgnoreCase) ? DerivedSourceState.Current
            : DerivedSourceState.Changed, title);
    }

    private (LibraryProject Project, LibraryItem Item)? Resolve(string itemId)
    {
        for (int depth = 0; depth < 8 && _items.TryGetValue(itemId, out var found); depth++)
        {
            if (!found.Item.IsLink)
            {
                return found;
            }

            itemId = found.Item.LinkedItemId!;
        }

        return null;
    }
}
