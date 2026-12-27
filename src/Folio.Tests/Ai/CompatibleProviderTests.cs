using System.Net;
using System.Net.Http;
using System.Text;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class CompatibleProviderTests
{
    public static IEnumerable<object[]> Connections() =>
    [
        [AiConnectionKind.Gemini, "Gemini", "https://generativelanguage.googleapis.com/v1beta/openai"],
        [AiConnectionKind.HuggingFace, "Hugging Face", "https://router.huggingface.co/v1"],
        [AiConnectionKind.Guidance, "Guidance AI (company)", "https://guidance.example/v1"],
        [AiConnectionKind.OpenAiCompatible, "Lab", "https://lab.example/v1"],
    ];

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task List_Answer_Continuation_RateLimit_AndErrors(AiConnectionKind kind, string name, string address)
    {
        var handler = new ScriptedHandler();
        using var http = new HttpClient(handler);
        var client = new OpenAiClient("secret-key", "demo-model", maxContinuations: 2, httpClient: http, baseAddress: address, connectionName: name, connectionKind: kind);

        handler.Enqueue(HttpStatusCode.OK, """{"data":[{"id":"models/gemini-demo"},{"id":"org/model:fastest"}]}""");
        IReadOnlyList<string> models = await client.ListModelsAsync();
        if (kind == AiConnectionKind.Gemini)
        {
            Assert.Contains("gemini-demo", models);
            Assert.DoesNotContain("models/gemini-demo", models);
        }
        else
        {
            Assert.Contains("org/model:fastest", models);
        }

        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":"<think>secret</think>visible"},"finish_reason":"stop"}]}""");
        Assert.Equal("visible", await client.CompleteAsync("s", "u"));

        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":"part-one "},"finish_reason":"length"}]}""");
        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":"part-two"},"finish_reason":"stop"}]}""");
        Assert.Equal("part-one part-two", await client.CompleteAsync("s", "u"));

        handler.Enqueue(HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}""", retryAfterZero: true);
        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":"after-limit"},"finish_reason":"stop"}]}""");
        Assert.Equal("after-limit", await client.CompleteAsync("s", "u"));

        await AssertError(client, handler, HttpStatusCode.Unauthorized, "key refused");
        await AssertError(client, handler, HttpStatusCode.NotFound, "model unknown");
        await AssertError(client, handler, HttpStatusCode.TooManyRequests, "limit reached", retries: true);
        await AssertError(client, handler, HttpStatusCode.BadGateway, "unexpected answer", retries: true);
        await AssertError(client, handler, HttpStatusCode.Redirect, "redirected");

        handler.Throw = new HttpRequestException("no route");
        var unreachable = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("s", "u"));
        Assert.Contains("address not reachable", unreachable.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(name, unreachable.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key", unreachable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyOutputAtLimit_StopsAfterOneCall()
    {
        var handler = new ScriptedHandler();
        using var http = new HttpClient(handler);
        var client = new OpenAiClient("k", "thinker", maxContinuations: 4, httpClient: http, connectionName: "Lab");
        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":null},"finish_reason":"length"}]}""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("s", "u"));
        Assert.Contains("thinking", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Key_IsNotSentToAnotherHost()
    {
        var handler = new ScriptedHandler();
        using var http = new HttpClient(handler);
        var client = new OpenAiClient("secret-key", "m", httpClient: http, baseAddress: "https://one.example/v1", connectionName: "One");
        handler.Enqueue(HttpStatusCode.OK, """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""");
        await client.CompleteAsync("s", "u");
        Assert.All(handler.Hosts, host => Assert.Equal("one.example", host));
        Assert.All(handler.Authorizations, auth => Assert.Equal("Bearer secret-key", auth));
    }

    private static async Task AssertError(
        OpenAiClient client,
        ScriptedHandler handler,
        HttpStatusCode status,
        string fragment,
        bool retries = false)
    {
        handler.Throw = null;
        int times = retries ? 4 : 1;
        for (int i = 0; i < times; i++)
        {
            handler.Enqueue(status, """{"error":{"message":"nope"}}""", retryAfterZero: status == HttpStatusCode.TooManyRequests);
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("s", "u"));
        Assert.Contains(fragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new();
        public int Calls { get; private set; }
        public Exception? Throw { get; set; }
        public List<string> Hosts { get; } = [];
        public List<string> Authorizations { get; } = [];

        public void Enqueue(HttpStatusCode status, string body, bool retryAfterZero = false)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            if (retryAfterZero)
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            }

            _responses.Enqueue(response);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Hosts.Add(request.RequestUri?.Host ?? string.Empty);
            Authorizations.Add(request.Headers.Authorization?.ToString() ?? string.Empty);
            if (Throw is not null)
            {
                throw Throw;
            }

            return Task.FromResult(_responses.Dequeue());
        }
    }
}
