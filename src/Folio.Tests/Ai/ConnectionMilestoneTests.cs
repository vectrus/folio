using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class ConnectionMilestoneTests
{
    [Fact]
    public void ExistingSettingsFile_LoadsModelsPairsAndKeys_AndWritesSafetyCopy()
    {
        SettingsIsolation.ResetFolder();
        string anthropic = SecretStore.Protect("anthropic-secret");
        string openai = SecretStore.Protect("openai-secret");
        string json =
            $$"""
            {
              "AnthropicApiKeyProtected": "{{anthropic}}",
              "OpenAiApiKeyProtected": "{{openai}}",
              "ModelAProvider": "Anthropic",
              "ModelAId": "claude-sonnet-5-5",
              "ModelBProvider": "OpenAi",
              "ModelBId": "gpt-4o",
              "ResearchPrimarySlot": "A",
              "ResearchPartnerSlot": "B",
              "OllamaUrl": "http://127.0.0.1:11434"
            }
            """;
        File.WriteAllText(AppSettings.SettingsPath, json);

        AppSettings loaded = AppSettings.Load();

        Assert.Equal("claude-sonnet-5-5", loaded.ModelAId);
        Assert.Equal("gpt-4o", loaded.ModelBId);
        Assert.Equal(ModelSlot.A, loaded.ResearchPrimarySlot);
        Assert.Equal(ModelSlot.B, loaded.ResearchPartnerSlot);
        Assert.Equal("anthropic-secret", SecretStore.Unprotect(loaded.AnthropicApiKeyProtected));
        Assert.Equal("openai-secret", SecretStore.Unprotect(loaded.OpenAiApiKeyProtected));
        Assert.Equal(AiConnection.AnthropicId, loaded.ModelAConnectionId);
        Assert.Equal(AiConnection.OpenAiId, loaded.ModelBConnectionId);
        string copy = Path.Combine(SettingsIsolation.DirectoryPath, "settings.pre-providers.json");
        Assert.True(File.Exists(copy));
        Assert.Contains("anthropic-secret", SecretStore.Unprotect(
            JsonDocument.Parse(File.ReadAllText(copy)).RootElement.GetProperty("AnthropicApiKeyProtected").GetString()));
        Assert.DoesNotContain("ModelAConnectionId", File.ReadAllText(copy), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DefaultRequests_MatchP0Snapshots()
    {
        var snapshots = new ProviderRequestSnapshotTests();
        await snapshots.Anthropic_DefaultCompleteRequest_MatchesP0Snapshot();
        await snapshots.OpenAi_DefaultCompleteRequest_MatchesP0Snapshot();
    }

    [Fact]
    public void SlotWithoutKeyRequirement_IsReadyInEveryWindow()
    {
        SettingsIsolation.ResetFolder();
        var settings = new AppSettings
        {
            ModelAConnectionId = AiConnection.OllamaId,
            ModelBConnectionId = AiConnection.OllamaId,
            ModelAId = "qwen2.5:7b-instruct",
            ModelBId = "qwen2.5:7b-instruct",
            OllamaUrl = "http://127.0.0.1:11434",
        };
        settings.Save();
        AppSettings loaded = AppSettings.Load();
        Assert.True(loaded.CanUseSlot(ModelSlot.A));
        Assert.True(loaded.CanUseSlot(ModelSlot.B));
        Assert.True(loaded.CanRedTeam());
        Assert.True(string.IsNullOrEmpty(loaded.DescribeSlotBlocker(ModelSlot.A)));

        RunSta(() =>
        {
            var research = new ResearchWindow("doc.md", "# Doc\n\nText.", _ => { }, ResearchMode.Research);
            research.Close();

            var red = new RedTeamWindow("doc.md", "# Doc\n\nText.", _ => { });
            red.Close();

            var discuss = new DiscussWindow(
                () => new DiscussHostState(
                    new DiscussTabSnapshot("tab1", "Notes", "# Notes\n\nTyped edges.", "Typed edges."),
                    [new DiscussTabSnapshot("tab1", "Notes", "# Notes\n\nTyped edges.", "Typed edges.")]),
                _ => { },
                (_, _) => { },
                _ => { });
            discuss.Close();

            var blog = new BlogWindow("Notes", "# Notes\n\nThe lamp goes on.", _ => { });
            blog.Close();

            var summarize = new SummarizeWindow("Notes", "# Notes\n\nEnough text to summarize a short document.", _ => { });
            summarize.Close();

            var combine = new CombineDialog();
            combine.Close();

            var edit = new SelectionAssistWindow("Doc", "Intro. Selected sentence. Outro.", 7, 18, SelectionAssistAction.Edit);
            edit.Close();

            var skillSettings = AppSettings.Load();
            var skills = new FolioSkillWindow(
                new FolioSkillService(skillSettings),
                "Doc",
                "# Doc\n\nText.",
                skill: null,
                allowGenerate: true);
            skills.Close();

            var settingsWindow = new SettingsWindow();
            settingsWindow.Close();
        });
    }

    [Fact]
    public void LocalModelNamedGpt4oMini_DoesNotGetOpenAiLimits()
    {
        var settings = new AppSettings { MaxOutputTokens = 32_768 };
        settings.EnsureConnections();
        settings.ModelAConnectionId = AiConnection.OllamaId;
        settings.ModelAId = "gpt-4o-mini";

        Assert.Equal(32_768, settings.ClampMaxOutputTokensFor(ModelSlot.A));
        Assert.Equal(16_384, AiModelLimits.ClampOutputTokens(AiProvider.OpenAi, "gpt-4o-mini", 32_768));
    }

    [Fact]
    public async Task TwoCustomConnections_SameModelId_ReachOwnServerWithOwnKey()
    {
        var handler = new HostAndKeyHandler();
        AiClients.HandlerOverrideForTests = handler;
        try
        {
            var settings = new AppSettings();
            settings.EnsureConnections();
            var first = new AiConnection
            {
                Id = "custom-one",
                Name = "Lab one",
                Kind = AiConnectionKind.OpenAiCompatible,
                BaseAddress = "https://one.example/v1",
                KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
            };
            var second = new AiConnection
            {
                Id = "custom-two",
                Name = "Lab two",
                Kind = AiConnectionKind.OpenAiCompatible,
                BaseAddress = "https://two.example/v1/",
                KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
            };
            settings.SetConnectionApiKey(first, "key-one");
            settings.SetConnectionApiKey(second, "key-two");
            settings.Connections.Add(first);
            settings.Connections.Add(second);
            settings.ModelAConnectionId = first.Id;
            settings.ModelBConnectionId = second.Id;
            settings.ModelAId = "shared-model";
            settings.ModelBId = "shared-model";

            IAiClient a = AiClients.Create(settings, ModelSlot.A, AiActivity.Discuss);
            IAiClient b = AiClients.Create(settings, ModelSlot.B, AiActivity.Discuss);
            Assert.Equal("ok", await a.CompleteAsync("s", "u"));
            Assert.Equal("ok", await b.CompleteAsync("s", "u"));

            Assert.Equal(2, handler.Calls.Count);
            Assert.Equal("one.example", handler.Calls[0].Host);
            Assert.Equal("Bearer key-one", handler.Calls[0].Authorization);
            Assert.Equal("two.example", handler.Calls[1].Host);
            Assert.Equal("Bearer key-two", handler.Calls[1].Authorization);
        }
        finally
        {
            AiClients.HandlerOverrideForTests = null;
        }
    }

    [Fact]
    public void NewSettingsFile_KeepsAnthropicAndOpenAiFieldsForOlderFolio()
    {
        SettingsIsolation.ResetFolder();
        var settings = new AppSettings();
        settings.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        settings.SetApiKey(AiProvider.OpenAi, "openai-secret");
        settings.ModelAId = "claude-sonnet-5-5";
        settings.ModelBId = "gpt-4o";
        settings.Save();

        using var doc = JsonDocument.Parse(File.ReadAllText(AppSettings.SettingsPath));
        JsonElement root = doc.RootElement;
        Assert.Equal("Anthropic", root.GetProperty("ModelAProvider").GetString());
        Assert.Equal("OpenAi", root.GetProperty("ModelBProvider").GetString());
        Assert.Equal("anthropic-secret", SecretStore.Unprotect(root.GetProperty("AnthropicApiKeyProtected").GetString()));
        Assert.Equal("openai-secret", SecretStore.Unprotect(root.GetProperty("OpenAiApiKeyProtected").GetString()));
        Assert.False(root.TryGetProperty("ModelAProvider", out var provider) &&
                     provider.GetString() is not ("Anthropic" or "OpenAi"));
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

    private sealed class HostAndKeyHandler : HttpMessageHandler
    {
        public List<(string Host, string Authorization)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((
                request.RequestUri?.Host ?? string.Empty,
                request.Headers.Authorization?.ToString() ?? string.Empty));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        }
    }
}
