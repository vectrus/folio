namespace Folio.App.Search;

public enum WebSearchProviderKind
{
    Tavily,
    Brave,
    Both,
    Articles,
    Books,
}

public sealed record WebSearchHit(string Title, string Url, string Snippet, string Provider)
{
    /// <summary>The passages that Folio read in a book. The page at <see cref="Url"/> has only the catalogue entry.</summary>
    public string BookText { get; init; } = string.Empty;
}

public sealed record WebSearchResult(
    IReadOnlyList<WebSearchHit> Hits,
    string Markdown,
    string StatusSummary,
    IReadOnlyList<string> Warnings);
