using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App.Ai;

/// <summary>
/// Shared optional-context pipeline used by Research, Red-team, Blog, and Discuss:
/// runs web search (if requested), builds library/memory/guidance context via
/// <see cref="SessionAssistContext"/>, and packs everything under budget via
/// <see cref="PromptContextPacker"/>. Each window keeps its own small differences
/// (fallback query text, whether web-search warnings surface in the status line,
/// what document text gets packed) by passing the matching parameters below.
/// </summary>
public static class RoundContextBuilder
{
    public delegate Task<WebSearchResult> WebSearchRunner(
        WebSearchProviderKind provider,
        IReadOnlyList<string> queries,
        CancellationToken cancellationToken);

    public static async Task<PackedPromptContext> BuildAsync(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        bool attachLibrary,
        string? attachProjectId,
        IReadOnlyList<string>? attachItemIds,
        bool includeMemory,
        bool includeGuidance,
        bool webSearchEnabled,
        string? webSearchQueriesText,
        WebSearchProviderKind webSearchProviderKind,
        CancellationToken cancellationToken,
        string? memoryQueryText = null,
        string? webSearchFallbackQuery = null,
        string? packDocumentMarkdown = null,
        bool includeWebSearchWarnings = true,
        Action<string>? onStatus = null,
        LibraryStore? libraryStore = null,
        WebSearchRunner? webSearchRunner = null,
        string? sessionSourcesMarkdown = null,
        string? furtherReadingMarkdown = null,
        MemoryReach? memoryReach = null)
    {
        string? web = null;
        IReadOnlyList<WebSearchHit>? webHits = null;
        var notes = new List<string>();
        int max = settings.ClampMaxInputCharacters();

        var assist = await Task.Run(
            () => SessionAssistContext.Build(
                settings,
                documentMarkdown,
                memoryQueryText ?? (documentTitle + "\n\n" + documentMarkdown),
                attachLibrary,
                attachProjectId,
                attachItemIds,
                includeMemory,
                includeGuidance,
                webSearchEnabled,
                libraryStore,
                packDocumentMarkdown?.Length,
                memoryReach),
            cancellationToken).ConfigureAwait(true);
        notes.AddRange(assist.Notes);

        if (webSearchEnabled)
        {
            onStatus?.Invoke("Running web search…");
            var queries = WebSearchService.ParseQueries(webSearchQueriesText);
            if (queries.Count == 0)
            {
                queries = new[] { webSearchFallbackQuery ?? documentTitle };
            }

            Task<WebSearchResult> RunDefaultAsync(
                WebSearchProviderKind provider,
                IReadOnlyList<string> qs,
                CancellationToken ct) =>
                new WebSearchService(settings).SearchAsync(provider, qs, maxResultsPerQuery: 5, ct);

            var result = await (webSearchRunner ?? RunDefaultAsync)(webSearchProviderKind, queries, cancellationToken);
            web = result.Markdown;
            webHits = result.Hits;
            notes.Add(result.StatusSummary);
            if (includeWebSearchWarnings)
            {
                foreach (string warning in result.Warnings.Take(3))
                {
                    notes.Add(warning);
                }
            }
        }

        var packed = PromptContextPacker.Pack(
            packDocumentMarkdown ?? documentMarkdown,
            assist.LibraryMarkdown,
            web,
            max,
            assist.MemoryMarkdown,
            assist.GuidanceMarkdown,
            sessionSourcesMarkdown,
            furtherReadingMarkdown,
            webHits);
        if (notes.Count > 0)
        {
            packed = packed with { StatusSummary = string.Join(" ", notes) + " " + packed.StatusSummary };
        }

        return packed;
    }
}
