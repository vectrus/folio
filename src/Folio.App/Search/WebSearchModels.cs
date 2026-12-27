namespace Folio.App.Search;

public enum WebSearchProviderKind
{
    Tavily,
    Brave,
    Both,
    Articles,
}

public sealed record WebSearchHit(string Title, string Url, string Snippet, string Provider);

public sealed record WebSearchResult(
    IReadOnlyList<WebSearchHit> Hits,
    string Markdown,
    string StatusSummary,
    IReadOnlyList<string> Warnings);
