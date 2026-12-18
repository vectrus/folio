using System.Net;
using System.Net.Http;
using System.Text;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class UrlIngestServiceTests
{
    [Fact]
    public async Task IngestAsync_HtmlPage_ViaMockHandler_PopulatesMarkdown()
    {
        const string html = """
            <html><head><title>Sample Article</title></head>
            <body><article>
            <p>Enough non-whitespace HTML body text for Folio URL ingest capability checks here.</p>
            </article></body></html>
            """;

        using var handler = new StubHttpHandler(HttpStatusCode.OK, "text/html; charset=utf-8", html);
        using var fetcher = new WebPageFetcher(handler);

        DocumentIngestResult result = await UrlIngestService.IngestAsync(
            "https://example.com/article",
            youtube: null,
            web: fetcher,
            maxCharacters: 50_000);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(SourceKind.Url, result.SourceKind);
        Assert.Contains("# Sample Article", result.Markdown!, StringComparison.Ordinal);
        Assert.Contains("Source: https://example.com/article", result.Markdown!, StringComparison.Ordinal);
        Assert.Contains("Enough non-whitespace HTML body", result.Markdown!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IngestAsync_YouTube_WithCaptions_ReturnsTranscript()
    {
        var youtube = new StubYoutubeTranscriptProvider(
            YoutubeTranscriptResult.Ok(
                "Demo Video",
                "Enough caption text here for the YouTube transcript capability threshold!!"));

        DocumentIngestResult result = await UrlIngestService.IngestAsync(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            youtube: youtube,
            web: null,
            maxCharacters: 50_000);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(SourceKind.YouTube, result.SourceKind);
        Assert.Contains("# Demo Video", result.Markdown!, StringComparison.Ordinal);
        Assert.Contains("Source: https://www.youtube.com/watch?v=dQw4w9WgXcQ", result.Markdown!, StringComparison.Ordinal);
        Assert.Contains("Enough caption text", result.Markdown!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IngestAsync_YouTube_WithoutCaptions_FailsClearly()
    {
        var youtube = new StubYoutubeTranscriptProvider(
            YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage));

        DocumentIngestResult result = await UrlIngestService.IngestAsync(
            "https://youtu.be/dQw4w9WgXcQ",
            youtube: youtube);

        Assert.False(result.Success);
        Assert.Equal(SourceKind.YouTube, result.SourceKind);
        Assert.Contains("no accessible captions/transcript", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IngestAsync_UnsupportedVideoHost_Fails()
    {
        DocumentIngestResult result = await UrlIngestService.IngestAsync("https://vimeo.com/123456789");

        Assert.False(result.Success);
        Assert.Equal(SourceKind.UnsupportedVideo, result.SourceKind);
        Assert.Contains("not supported", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IngestAsync_EmptyHtml_Fails()
    {
        const string html = "<html><head><title>Empty</title></head><body><script>var x=1;</script></body></html>";
        using var handler = new StubHttpHandler(HttpStatusCode.OK, "text/html", html);
        using var fetcher = new WebPageFetcher(handler);

        DocumentIngestResult result = await UrlIngestService.IngestAsync(
            "https://example.com/empty",
            web: fetcher);

        Assert.False(result.Success);
        Assert.Equal(SourceKind.Url, result.SourceKind);
        Assert.Contains("no usable extractable text", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LiveUrlIngest_Optional_EnvFlag()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("Folio_LIVE_URL_TESTS"), "1", StringComparison.Ordinal))
        {
            return; // skipped intentionally — do not fail CI
        }

        DocumentIngestResult result = await UrlIngestService.IngestAsync("https://example.com/");
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Contains("Source: https://example.com/", result.Markdown!, StringComparison.Ordinal);
    }

    private sealed class StubYoutubeTranscriptProvider(YoutubeTranscriptResult result) : IYoutubeTranscriptProvider
    {
        public Task<YoutubeTranscriptResult> TryGetTranscriptAsync(
            string videoId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class StubHttpHandler(HttpStatusCode status, string contentType, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType.Split(';')[0].Trim()),
            };
            response.Content.Headers.ContentType =
                new System.Net.Http.Headers.MediaTypeHeaderValue(contentType.Split(';')[0].Trim())
                {
                    CharSet = "utf-8",
                };
            return Task.FromResult(response);
        }
    }
}
