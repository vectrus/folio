using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class AiHttpClientRetryTests
{
    private const string AnthropicSuccessBody =
        """{"content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn"}""";

    private const string OpenAiSuccessBody =
        """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""";

    [Fact]
    public async Task Anthropic_RateLimited429ThenOk_SucceedsWithoutThrowing()
    {
        var handler = new StubSequenceHandler(call => call == 1
            ? RateLimitedResponse()
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(AnthropicSuccessBody, Encoding.UTF8, "application/json"),
            });

        using var httpClient = new HttpClient(handler);
        var client = new AnthropicClient("test-key", "claude-sonnet-5-5", httpClient: httpClient);

        string result = await client.CompleteAsync("system", "user");

        Assert.Equal("ok", result);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Anthropic_Persistent500_ThrowsAfterExhaustingRetries()
    {
        var handler = new StubSequenceHandler(_ => ServerErrorResponse("Anthropic"));
        using var httpClient = new HttpClient(handler);
        var client = new AnthropicClient("test-key", "claude-sonnet-5-5", httpClient: httpClient);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("system", "user"));
        Assert.Equal(4, handler.CallCount);
    }

    [Fact]
    public async Task OpenAi_RateLimited429ThenOk_SucceedsWithoutThrowing()
    {
        var handler = new StubSequenceHandler(call => call == 1
            ? RateLimitedResponse()
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(OpenAiSuccessBody, Encoding.UTF8, "application/json"),
            });

        using var httpClient = new HttpClient(handler);
        var client = new OpenAiClient("test-key", "gpt-4o", httpClient: httpClient);

        string result = await client.CompleteAsync("system", "user");

        Assert.Equal("ok", result);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task OpenAi_Persistent500_ThrowsAfterExhaustingRetries()
    {
        var handler = new StubSequenceHandler(_ => ServerErrorResponse("OpenAI"));
        using var httpClient = new HttpClient(handler);
        var client = new OpenAiClient("test-key", "gpt-4o", httpClient: httpClient);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("system", "user"));
        Assert.Equal(4, handler.CallCount);
    }

    private static HttpResponseMessage RateLimitedResponse()
    {
        var response = new HttpResponseMessage((HttpStatusCode)429)
        {
            Content = new StringContent("""{"error":{"message":"rate limited"}}""", Encoding.UTF8, "application/json"),
        };
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
        return response;
    }

    private static HttpResponseMessage ServerErrorResponse(string provider) =>
        new(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent($$$"""{"error":{"message":"{{{provider}}} is down"}}""", Encoding.UTF8, "application/json"),
        };

    private sealed class StubSequenceHandler(Func<int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(CallCount));
        }
    }
}
