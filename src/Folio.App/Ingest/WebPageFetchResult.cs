namespace Folio.App.Ingest;

public sealed record WebPageFetchResult(
    bool Success,
    string? ContentType,
    string? Body,
    string? ErrorMessage)
{
    public static WebPageFetchResult Ok(string contentType, string body) =>
        new(true, contentType, body, null);

    public static WebPageFetchResult Fail(string message) =>
        new(false, null, null, message);
}

public interface IWebPageFetcher
{
    Task<WebPageFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken = default);
}
