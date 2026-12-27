using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class ProviderRequestSnapshotTests
{
    [Fact]
    public async Task Anthropic_DefaultCompleteRequest_MatchesP0Snapshot()
    {
        string body = await CaptureCompleteBodyAsync(
            http => new AnthropicClient("snapshot-key", AppSettings.DefaultAnthropicModel, httpClient: http),
            """{"content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn"}""");

        AssertSnapshot("anthropic-complete.json", body);
        Assert.DoesNotContain("temperature", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("snapshot-key", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAi_DefaultCompleteRequest_MatchesP0Snapshot()
    {
        string body = await CaptureCompleteBodyAsync(
            http => new OpenAiClient("snapshot-key", AppSettings.DefaultOpenAiModel, httpClient: http),
            """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""");

        AssertSnapshot("openai-complete.json", body);
        Assert.Contains("\"temperature\":0.2", body.Replace(" ", string.Empty), StringComparison.Ordinal);
        Assert.DoesNotContain("snapshot-key", body, StringComparison.Ordinal);
    }

    private static async Task<string> CaptureCompleteBodyAsync(
        Func<HttpClient, IAiClient> create,
        string responseBody)
    {
        var handler = new CaptureHandler(responseBody);
        using var http = new HttpClient(handler);
        IAiClient client = create(http);
        string result = await client.CompleteAsync("system-snapshot", "user-snapshot");
        Assert.Equal("ok", result);
        Assert.False(string.IsNullOrWhiteSpace(handler.Body));
        return handler.Body!;
    }

    private static void AssertSnapshot(string fileName, string actualJson)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Ai", "Snapshots", fileName);
        Assert.True(File.Exists(path), "Missing P0 snapshot: " + path);
        string expected = File.ReadAllText(path);
        Assert.Equal(Normalize(expected), Normalize(actualJson));
    }

    private static string Normalize(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
    }

    private sealed class CaptureHandler(string responseBody) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }
}
