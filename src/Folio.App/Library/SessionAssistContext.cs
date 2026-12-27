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
        LibraryStore? libraryStore = null,
        int? packedDocumentLength = null)
    {
        var notes = new List<string>();
        var store = libraryStore ?? LibraryStore.FromSettings(settings);
        store.EnsureInitialized();

        int max = settings.ClampMaxInputCharacters();
        int remaining = Math.Max(0, max - (packedDocumentLength ?? documentMarkdown?.Length ?? 0));

        var guidanceStore = GlobalGuidanceStore.ForLibrary(store);
        // MORAL.md gets its room first. Without that room the session does not start.
        int guidanceBudget = Math.Min(
            GlobalGuidanceStore.DefaultPromptBudget,
            Math.Max(guidanceStore.LoadMoralPromptMarkdown(remaining).Length, remaining / 3));
        string? guidance;
        if (includeGuidance)
        {
            guidance = guidanceStore.LoadPromptMarkdown(guidanceBudget);
            notes.Add(guidance.Contains("## Global instruction", StringComparison.Ordinal)
                ? "Global guidance included."
                : "MORAL.md included in full. There was no room for all other guidance.");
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
            // Projects marked as private stay out of a session about something else.
            var excludeProjects = store.ListPrivateProjectIds().ToList();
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
                    excludeProjects.Add(projectId!);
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
            if (memory is not null)
            {
                string titles = string.Join(", ", query.Hits.Take(4).Select(h => "\"" + h.Node.Title + "\""));
                if (titles.Length > 0)
                {
                    notes.Add("From memory: " + titles + (query.Hits.Count > 4 ? $" and {query.Hits.Count - 4} more." : "."));
                }
            }
        }

        return new SessionAssistResult(library, memory, guidance, notes);
    }
}
