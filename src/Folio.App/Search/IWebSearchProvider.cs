namespace Folio.App.Search;

public interface IWebSearchProvider
{
    string Name { get; }

    Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken = default);
}
