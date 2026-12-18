namespace Folio.App.Library;

public sealed record SessionAssistResult(
    string? LibraryMarkdown,
    string? MemoryMarkdown,
    string? GuidanceMarkdown,
    IReadOnlyList<string> Notes);

/// <summary>
/// Builds the always-on compass plus optional library and geometric-memory context
/// for Research and Red-team, leaving room for a later web-search digest.
/// </summary>
public static class SessionAssistContext
{
    public static SessionAssistResult Build(
        AppSettings settings,
        string documentMarkdown,
        string queryText,
        bool attachLibrary,
        string? projectId,
        IReadOnlyList<string>? itemIds,
        bool includeMemory,
        bool includeGuidance,
        bool webSearchEnabled,
        LibraryStore? libraryStore = null)
    {
        var notes = new List<string>();
        var store = libraryStore ?? LibraryStore.FromSettings(settings);
        store.EnsureInitialized();

        int max = settings.ClampMaxInputCharacters();
        int remaining = Math.Max(0, max - (documentMarkdown?.Length ?? 0));

        var guidanceStore = GlobalGuidanceStore.ForLibrary(store);
        int guidanceBudget = Math.Min(GlobalGuidanceStore.DefaultPromptBudget, Math.Max(0, remaining / 3));
        string? guidance;
        if (includeGuidance)
        {
            guidance = guidanceStore.LoadPromptMarkdown(guidanceBudget);
            notes.Add("Global guidance included.");
        }
        else
        {
            guidance = guidanceStore.LoadMoralPromptMarkdown(guidanceBudget);
            notes.Add("Global moral included (required). Instruction and rules omitted.");
        }

        remaining = Math.Max(0, remaining - (guidance?.Length ?? 0));

        int optionalSlots = 0;
        if (attachLibrary && !string.IsNullOrWhiteSpace(projectId))
        {
            optionalSlots++;
        }

        if (includeMemory)
        {
            optionalSlots++;
        }

        if (webSearchEnabled)
        {
            optionalSlots++;
        }

        int slot = optionalSlots <= 0 ? remaining : Math.Max(0, remaining / optionalSlots);

        string? library = null;
        if (attachLibrary && !string.IsNullOrWhiteSpace(projectId))
        {
            var built = LibraryContextBuilder.Build(
                store,
                projectId!,
                itemIds is { Count: > 0 } ? itemIds : null,
                slot);
            library = built.Markdown;
            notes.Add(built.Summary);
        }

        string? memory = null;
        if (includeMemory)
        {
            IReadOnlyCollection<string>? excludeProjects = null;
            IReadOnlyCollection<string>? excludeNodes = null;
            if (attachLibrary && !string.IsNullOrWhiteSpace(projectId))
            {
                if (itemIds is { Count: > 0 })
                {
                    excludeNodes = itemIds
                        .Select(id => GeometricMemoryMath.NodeId(projectId!, id))
                        .ToList();
                }
                else
                {
                    excludeProjects = new[] { projectId! };
                }
            }

            var query = GeometricMemoryStore.ForLibrary(store).Query(
                store,
                queryText,
                slot,
                excludeNodeIds: excludeNodes,
                excludeProjectIds: excludeProjects);
            memory = string.IsNullOrWhiteSpace(query.Markdown) ? null : query.Markdown;
            notes.Add(query.Summary);
        }

        return new SessionAssistResult(library, memory, guidance, notes);
    }
}
