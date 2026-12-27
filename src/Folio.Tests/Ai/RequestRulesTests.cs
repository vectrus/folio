using System.Net;
using System.Net.Http;
using System.Text;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class RequestRulesTests
{
    [Theory]
    [InlineData(TemperatureChoice.Automatic)]
    [InlineData(TemperatureChoice.Precise)]
    [InlineData(TemperatureChoice.Balanced)]
    [InlineData(TemperatureChoice.Creative)]
    [InlineData(TemperatureChoice.Custom)]
    public void ClaudeSonnet55_NeverReceivesTemperature(TemperatureChoice choice)
    {
        AiResolvedRequest resolved = AiRequestRules.Resolve(
            AiConnectionKind.Anthropic, "claude-sonnet-5-5", EffortLevel.High, AiActivity.Write, choice, 0.9);
        Assert.Null(resolved.Temperature);
        Assert.Contains("not supported", resolved.TemperatureNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Gpt5_ReceivesNoTemperature_Gpt52_OnlyWhenEffortOff_Gpt4o_GetsAutomatic()
    {
        Assert.Null(AiRequestRules.Resolve(AiConnectionKind.OpenAi, "gpt-5", EffortLevel.ModelDefault, AiActivity.Discuss, TemperatureChoice.Automatic).Temperature);
        Assert.Null(AiRequestRules.Resolve(AiConnectionKind.OpenAi, "gpt-5.2", EffortLevel.High, AiActivity.Discuss, TemperatureChoice.Precise).Temperature);
        Assert.Equal(0.2, AiRequestRules.Resolve(AiConnectionKind.OpenAi, "gpt-5.2", EffortLevel.ModelDefault, AiActivity.Discuss, TemperatureChoice.Automatic).Temperature);
        Assert.Equal(0.2, AiRequestRules.Resolve(AiConnectionKind.OpenAi, "gpt-4o", EffortLevel.ModelDefault, AiActivity.Discuss, TemperatureChoice.Automatic).Temperature);
    }

    [Fact]
    public void Table_CoversEveryKindActivityAndChoice()
    {
        foreach (AiConnectionKind kind in Enum.GetValues<AiConnectionKind>())
        {
            foreach (AiActivity activity in Enum.GetValues<AiActivity>())
            {
                foreach (TemperatureChoice choice in Enum.GetValues<TemperatureChoice>())
                {
                    AiResolvedRequest resolved = AiRequestRules.Resolve(kind, "demo", EffortLevel.Medium, activity, choice, 0.4);
                    Assert.False(string.IsNullOrWhiteSpace(resolved.TemperatureNote));
                    Assert.False(string.IsNullOrWhiteSpace(resolved.EffortNote));
                    double? expected = choice switch
                    {
                        TemperatureChoice.Precise => 0.2,
                        TemperatureChoice.Balanced => 0.7,
                        TemperatureChoice.Creative => 1.0,
                        TemperatureChoice.Custom => kind == AiConnectionKind.Anthropic ? 0.4 : 0.4,
                        _ => kind is AiConnectionKind.Anthropic or AiConnectionKind.Gemini ? null : 0.2,
                    };
                    Assert.Equal(expected, resolved.Temperature);
                }
            }
        }
    }

    [Fact]
    public void Gemini_WarnsBelowOne()
    {
        Assert.Contains("1.0", AiRequestRules.GeminiTemperatureWarning(AiConnectionKind.Gemini, 0.2), StringComparison.Ordinal);
        Assert.Equal(string.Empty, AiRequestRules.GeminiTemperatureWarning(AiConnectionKind.Gemini, 1.0));
    }

    [Fact]
    public async Task RejectedTemperature_RetriesOnce_AndTellsTheUser()
    {
        var handler = new RejectThenOkHandler();
        using var http = new HttpClient(handler);
        var request = AiRequestRules.Resolve(
            AiConnectionKind.OpenAiCompatible, "mystery", EffortLevel.ModelDefault, AiActivity.Discuss, TemperatureChoice.Precise);
        var client = new OpenAiClient("k", "mystery", httpClient: http, connectionName: "Lab", connectionKind: AiConnectionKind.OpenAiCompatible, request: request);

        string answer = await client.CompleteAsync("s", "u");
        Assert.Equal("ok", answer);
        Assert.Equal(2, handler.Calls);
        Assert.Contains("temperature", handler.Bodies[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("temperature", handler.Bodies[1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("retried once", AiRequestRules.LastNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AutomaticRequests_MatchP0Snapshots()
    {
        var snapshots = new ProviderRequestSnapshotTests();
        await snapshots.Anthropic_DefaultCompleteRequest_MatchesP0Snapshot();
        await snapshots.OpenAi_DefaultCompleteRequest_MatchesP0Snapshot();

        var settings = new AppSettings();
        settings.SetApiKey(AiProvider.Anthropic, "snapshot-key");
        settings.SetApiKey(AiProvider.OpenAi, "snapshot-key");
        settings.EnsureConnections();
        var handler = new CaptureHandler();
        AiClients.HandlerOverrideForTests = handler;
        try
        {
            handler.Response = """{"content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn"}""";
            IAiClient anthropic = AiClients.Create(settings, ModelSlot.A, AiActivity.Discuss);
            Assert.Equal("ok", await anthropic.CompleteAsync("system-snapshot", "user-snapshot"));
            Assert.DoesNotContain("temperature", handler.LastBody, StringComparison.OrdinalIgnoreCase);

            handler.Response = """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""";
            IAiClient openai = AiClients.Create(settings, ModelSlot.B, AiActivity.Discuss);
            Assert.Equal("ok", await openai.CompleteAsync("system-snapshot", "user-snapshot"));
            Assert.Contains("\"temperature\":0.2", handler.LastBody.Replace(" ", string.Empty), StringComparison.Ordinal);
        }
        finally
        {
            AiClients.HandlerOverrideForTests = null;
        }
    }

    [Fact]
    public void Notes_StateWhatWasSent()
    {
        var settings = new AppSettings();
        settings.EnsureConnections();
        settings.ModelAId = "claude-sonnet-5-5";
        settings.ResearchTemperature = TemperatureChoice.Creative;
        var service = new ResearchService(
            settings,
            "Doc",
            "A short capable markdown document about the subject under study.",
            guidanceContext: "MORAL",
            factory: (_, _) => new OkClient());
        string notes = service.BuildNotesMarkdown();
        Assert.Contains("- Model A:", notes, StringComparison.Ordinal);
        Assert.Contains("temperature not supported", notes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("temperature 1", notes, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class OkClient : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default) =>
            Task.FromResult("ok");
        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["x"]);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string Response { get; set; } = "{}";
        public string LastBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Response, Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class RejectThenOkHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            if (Calls == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"temperature is not supported"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""", Encoding.UTF8, "application/json"),
            };
        }
    }
}
