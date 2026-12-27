using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ai;

public class OllamaMilestoneTests
{
    private const string Fact = "FOLIO-CODE-ZX9";

    [Fact]
    public async Task LongDocument_RefusesRatherThanAnsweringFromPartialText()
    {
        string document = Fact + "\n" + new string('a', 199_604 - Fact.Length - 1);
        var settings = LocalSettings();
        var handler = new FakeOllama();
        using var http = new HttpClient(handler);
        var service = new DiscussService(
            settings,
            "Long",
            document,
            factory: (_, _) => new OllamaClient(settings.OllamaUrl, "qwen2.5:7b-instruct", httpClient: http, numCtx: 16_384));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AskModelAsync(RedTeamSpeaker.ModelA, "What is the code at the start?"));
        Assert.Contains("too large", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, handler.ChatCalls);
        Assert.DoesNotContain("UNKNOWN", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarize_ChunksLongLocalDocument()
    {
        string document = Fact + "\n\n" + string.Join("\n\n", Enumerable.Range(0, 80).Select(i => $"## Section {i}\n\n" + new string('b', 800)));
        var settings = LocalSettings();
        settings.MaxInputCharacters = 10_000;
        var handler = new FakeOllama();
        using var http = new HttpClient(handler);
        var service = new SummarizeService(
            settings,
            factory: (_, _) => new OllamaClient(settings.OllamaUrl, "qwen2.5:7b-instruct", httpClient: http, numCtx: 16_384),
            pair: new ModelPair(ModelSlot.A, ModelSlot.B));

        SummarizeResult result = await service.SummarizeAsync("Long", document, maxInputCharacters: 10_000);
        Assert.True(result.UsedChunking);
        Assert.True(handler.ChatCalls > 1);
        Assert.All(handler.ChatBodies, body =>
        {
            Assert.Contains("\"truncate\":false", body.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"num_ctx\":16384", body.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains("Overview", result.Markdown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EachFeature_RunsOnceOnLocalModel()
    {
        var settings = LocalSettings();
        settings.MaxInputCharacters = 50_000;
        var handler = new FakeOllama();
        using var http = new HttpClient(handler);
        IAiClient Client() => new OllamaClient(settings.OllamaUrl, "qwen2.5:7b-instruct", httpClient: http, numCtx: 16_384);
        Folio.App.Ai.ResearchService.AiClientFactory researchFactory = (_, _) => Client();
        Folio.App.Ai.RedTeamService.AiClientFactory redFactory = (_, _) => Client();
        Folio.App.Ai.DiscussService.AiClientFactory discussFactory = (_, _) => Client();
        Folio.App.Ai.BlogPostService.AiClientFactory blogFactory = (_, _) => Client();
        Folio.App.Ai.SelectionAssistService.AiClientFactory editFactory = (_, _) => Client();
        Folio.App.Ai.FolioSkillService.AiClientFactory skillFactory = (_, _) => Client();

        const string doc = "# Notes\n\nThe lamp goes on. The code is FOLIO-CODE-ZX9. Enough text for a capable document.";

        var research = new ResearchService(settings, "Notes", doc, guidanceContext: GlobalGuidanceDefaults.Moral, factory: researchFactory);
        await research.RunPrimaryResearchAsync();
        await research.RunVerificationPassAsync();

        var red = new RedTeamService(settings, "Notes", doc, guidanceContext: GlobalGuidanceDefaults.Moral, factory: redFactory);
        await red.RunOpeningCritiqueAAsync();
        await red.RunOpeningCritiqueBAsync();

        var discuss = new DiscussService(settings, "Notes", doc, guidanceContext: GlobalGuidanceDefaults.Moral, factory: discussFactory);
        await discuss.AskModelAsync(RedTeamSpeaker.ModelA, "What is the code?");

        var blog = new BlogPostService(settings, "Notes", doc, brief: "Write a short note.", guidanceContext: GlobalGuidanceDefaults.Moral, factory: blogFactory);
        await blog.RunPrimaryDraftAsync();
        await blog.RunVerificationPassAsync();

        AiClients.HandlerOverrideForTests = handler;
        var combine = new AiCoherenceService();
        string coherent;
        try
        {
            coherent = await combine.MakeCoherentAsync(doc + "\n\n# Notes\n\nSecond copy.", settings, slot: ModelSlot.A);
        }
        finally
        {
            AiClients.HandlerOverrideForTests = null;
        }
        Assert.False(string.IsNullOrWhiteSpace(coherent));

        var edit = new SelectionAssistService(settings, "Notes", doc, doc.IndexOf("lamp", StringComparison.Ordinal), 4, GlobalGuidanceDefaults.Moral, editFactory);
        string rewritten = await edit.RewriteAsync(RedTeamSpeaker.ModelA, "keep it short");
        Assert.False(string.IsNullOrWhiteSpace(rewritten));

        string root = Path.Combine(Path.GetTempPath(), "Folio-ollama-skill-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FolioSkillStore(root);
            var skills = new FolioSkillService(settings, store, skillFactory);
            FolioSkill skill = await skills.GenerateAsync("Notes", doc);
            Assert.False(string.IsNullOrWhiteSpace(skill.Id));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }

        Assert.True(handler.ChatCalls >= 8);
    }

    [Fact]
    public void WindowsOpenWithoutDelay_WhenOllamaIsStopped()
    {
        SettingsIsolation.ResetFolder();
        LocalSettings().Save();
        var started = DateTime.UtcNow;
        RunSta(() =>
        {
            var research = new ResearchWindow("doc.md", "# Doc\n\nText.", _ => { }, ResearchMode.Research);
            research.Close();
            var discuss = new DiscussWindow(
                () => new DiscussHostState(
                    new DiscussTabSnapshot("tab1", "Notes", "# Notes\n\nTyped edges.", "Typed edges."),
                    [new DiscussTabSnapshot("tab1", "Notes", "# Notes\n\nTyped edges.", "Typed edges.")]),
                _ => { },
                (_, _) => { },
                _ => { });
            discuss.Close();
        });
        Assert.True((DateTime.UtcNow - started).TotalSeconds < 15);
    }

    [Fact]
    public async Task StoppedOllama_TellsTheUserWhatToDo()
    {
        var handler = new FakeOllama { Unreachable = true };
        using var http = new HttpClient(handler);
        var client = new OllamaClient("http://127.0.0.1:11434", "qwen2.5:7b-instruct", httpClient: http);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("s", "u"));
        Assert.Contains("not running", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Start Ollama", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MissingModel_ShowsPullCommand()
    {
        var handler = new FakeOllama { MissingModel = true };
        using var http = new HttpClient(handler);
        var client = new OllamaClient("http://127.0.0.1:11434", "missing:7b", httpClient: http);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync("s", "u"));
        Assert.Contains("ollama pull missing:7b", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatRequest_NeverTruncates_AndKeepsThinkingApart()
    {
        var handler = new FakeOllama { Thinking = "hidden plan", Answer = "visible answer" };
        using var http = new HttpClient(handler);
        var client = new OllamaClient("http://127.0.0.1:11434", "qwen2.5:7b-instruct", httpClient: http, numCtx: 8192);
        string answer = await client.CompleteAsync("sys", "user");
        Assert.Equal("visible answer", answer);
        Assert.DoesNotContain("hidden plan", answer, StringComparison.Ordinal);
        string body = handler.ChatBodies.Single().Replace(" ", string.Empty);
        Assert.Contains("\"truncate\":false", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"num_ctx\":8192", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_HidesEmbeddingModels_AndMarksCloud()
    {
        var handler = new FakeOllama();
        using var http = new HttpClient(handler);
        var client = new OllamaClient("http://127.0.0.1:11434", "qwen2.5:7b-instruct", httpClient: http);
        IReadOnlyList<OllamaModelInfo> models = await client.ListModelInfoAsync();
        Assert.DoesNotContain(models, m => m.Name.Contains("nomic-embed", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(models, m => m.Name.Contains("qwen2.5", StringComparison.OrdinalIgnoreCase) && !m.IsCloud);
        Assert.Contains(models, m => m.IsCloud);
    }

    private static AppSettings LocalSettings()
    {
        var settings = new AppSettings
        {
            ModelAConnectionId = AiConnection.OllamaId,
            ModelBConnectionId = AiConnection.OllamaId,
            ModelAId = "qwen2.5:7b-instruct",
            ModelBId = "qwen2.5:7b-instruct",
            OllamaUrl = "http://127.0.0.1:11434",
            MaxInputCharacters = 200_000,
        };
        settings.EnsureConnections();
        return settings;
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new Xunit.Sdk.XunitException(error.ToString());
        }
    }

    private sealed class FakeOllama : HttpMessageHandler
    {
        public bool Unreachable { get; set; }
        public bool MissingModel { get; set; }
        public string Answer { get; set; } = "### Overview\n\nLocal summary.\n\n### Key points\n- One\n\n### Notable details\n- Detail\n\n### Open questions\n- None";
        public string? Thinking { get; set; }
        public int ChatCalls { get; private set; }
        public List<string> ChatBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Unreachable)
            {
                throw new HttpRequestException("connection refused");
            }

            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/api/tags", StringComparison.OrdinalIgnoreCase))
            {
                return Json("""{"models":[{"name":"qwen2.5:7b-instruct"},{"name":"nomic-embed-text"},{"name":"gpt-oss:cloud"}]}""");
            }

            if (path.EndsWith("/api/show", StringComparison.OrdinalIgnoreCase))
            {
                string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                bool embed = body.Contains("nomic-embed", StringComparison.OrdinalIgnoreCase);
                bool cloud = body.Contains("cloud", StringComparison.OrdinalIgnoreCase);
                string caps = embed ? """["embedding"]""" : """["completion"]""";
                string cloudCap = cloud ? """["completion","cloud"]""" : caps;
                return Json($$"""{"capabilities":{{cloudCap}},"model_info":{"qwen2.context_length":32768},"size":4000000000}""");
            }

            if (path.EndsWith("/api/chat", StringComparison.OrdinalIgnoreCase))
            {
                ChatCalls++;
                string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                ChatBodies.Add(body);
                if (MissingModel)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = new StringContent("""{"error":"model not found"}""", Encoding.UTF8, "application/json"),
                    };
                }

                string thinking = Thinking is null ? "" : $",\"thinking\":{JsonSerializer.Serialize(Thinking)}";
                return Json($$"""{"message":{"role":"assistant","content":{{JsonSerializer.Serialize(Answer)}}{{thinking}}},"done":true,"done_reason":"stop"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
