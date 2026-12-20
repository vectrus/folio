using System.Net;
using System.Net.Http;
using System.Text;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class WebPageFetcherTests
{
    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://172.16.0.1/")]
    [InlineData("http://169.254.1.1/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[fc00::1]/")]
    public async Task FetchAsync_LocalOrPrivateIpLiteral_IsRefused(string url)
    {
        using var handler = new StubHttpHandler(HttpStatusCode.OK, "text/html", "<html></html>");
        using var fetcher = new WebPageFetcher(handler);

        WebPageFetchResult result = await fetcher.FetchAsync(new Uri(url));

        Assert.False(result.Success);
        Assert.Contains("local/internal network address", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_PublicUrl_IsUnaffected()
    {
        using var handler = new StubHttpHandler(HttpStatusCode.OK, "text/html", "<html><body>hi</body></html>");
        using var fetcher = new WebPageFetcher(handler);

        WebPageFetchResult result = await fetcher.FetchAsync(new Uri("https://example.com/"));

        Assert.True(result.Success, result.ErrorMessage);
    }

    private sealed class StubHttpHandler(HttpStatusCode status, string contentType, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType),
            };
            return Task.FromResult(response);
        }
    }
}
