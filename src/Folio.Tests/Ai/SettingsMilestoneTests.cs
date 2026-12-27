using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class SettingsMilestoneTests
{
    [Fact]
    public async Task Preview_EqualsCapturedRequest_ForEachActivity()
    {
        SettingsIsolation.ResetFolder();
        var settings = ReadyOpenAiSettings();
        settings.CheckCritiqueTemperature = TemperatureChoice.Precise;
        settings.SummarizeCombineTemperature = TemperatureChoice.Balanced;
        settings.ResearchTemperature = TemperatureChoice.Creative;
        settings.IdeasTemperature = TemperatureChoice.Precise;
        settings.WriteTemperature = TemperatureChoice.Balanced;
        settings.DiscussTemperature = TemperatureChoice.Automatic;
        settings.Save();

        foreach (AiActivity activity in Enum.GetValues<AiActivity>())
        {
            AppSettings loaded = AppSettings.Load();
            string preview = loaded.DescribeRequestPreview(ModelSlot.B, activity);
            AiResolvedRequest resolved = loaded.ResolveRequest(ModelSlot.B, activity);
            var handler = new CaptureHandler();
            AiClients.HandlerOverrideForTests = handler;
            try
            {
                IAiClient client = AiClients.Create(loaded, ModelSlot.B, activity);
                Assert.Equal("ok", await client.CompleteAsync("s", "u"));
                using var doc = JsonDocument.Parse(handler.LastBody);
                if (resolved.Temperature is double temperature)
                {
                    Assert.Equal(temperature, doc.RootElement.GetProperty("temperature").GetDouble());
                    Assert.Contains("temperature " + temperature.ToString(System.Globalization.CultureInfo.InvariantCulture), preview, StringComparison.Ordinal);
                }
                else
                {
                    Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
                    Assert.Contains(resolved.TemperatureNote, preview, StringComparison.Ordinal);
                }

                Assert.Contains(loaded.ConnectionOf(ModelSlot.B).Name, preview, StringComparison.Ordinal);
                Assert.Contains(loaded.ModelIdOf(ModelSlot.B), preview, StringComparison.Ordinal);
            }
            finally
            {
                AiClients.HandlerOverrideForTests = null;
            }
        }
    }

    [Fact]
    public void UsedFor_ChangesWhenAPairChanges()
    {
        var settings = new AppSettings { CombineSlot = ModelSlot.A };
        Assert.Contains("Combine AI", settings.DescribeUsedFor(ModelSlot.A), StringComparison.Ordinal);
        Assert.DoesNotContain("Combine AI", settings.DescribeUsedFor(ModelSlot.B), StringComparison.Ordinal);

        settings.CombineSlot = ModelSlot.B;
        Assert.Contains("Combine AI", settings.DescribeUsedFor(ModelSlot.B), StringComparison.Ordinal);
        Assert.DoesNotContain("Combine AI", settings.DescribeUsedFor(ModelSlot.A), StringComparison.Ordinal);
    }

    [Fact]
    public void ClaudePreview_SaysTemperatureIsNotSupported()
    {
        var settings = new AppSettings();
        settings.EnsureConnections();
        settings.WriteTemperature = TemperatureChoice.Creative;
        string preview = settings.DescribeRequestPreview(ModelSlot.A, AiActivity.Write);
        Assert.Contains("temperature not supported", preview, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("temperature 1", preview, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RemovingAConnection_NeverLeavesASlotPointingToNothing()
    {
        var settings = new AppSettings();
        settings.EnsureConnections();
        var custom = new AiConnection
        {
            Id = "custom-lab",
            Name = "Lab",
            Kind = AiConnectionKind.OpenAiCompatible,
            BaseAddress = "https://lab.example/v1",
        };
        settings.Connections.Add(custom);
        settings.ModelAConnectionId = custom.Id;

        Assert.False(settings.TryRemoveConnection(custom.Id, replacementId: null, out string error));
        Assert.Contains("Slots A", error, StringComparison.Ordinal);
        Assert.Equal(custom.Id, settings.ModelAConnectionId);

        Assert.True(settings.TryRemoveConnection(custom.Id, AiConnection.OpenAiId, out _));
        Assert.Equal(AiConnection.OpenAiId, settings.ModelAConnectionId);
        Assert.DoesNotContain(settings.Connections, c => c.Id == custom.Id);
        Assert.NotNull(settings.ConnectionOf(ModelSlot.A));
        Assert.False(string.IsNullOrWhiteSpace(settings.ConnectionOf(ModelSlot.A).Id));
    }

    [Fact]
    public void SettingsWindow_LoadsEveryTab_WithoutShowingKeys()
    {
        SettingsIsolation.ResetFolder();
        var settings = new AppSettings { OllamaUrl = "http://127.0.0.1:11435" };
        settings.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        settings.Save();

        RunSta(() =>
        {
            var window = new SettingsWindow();
            foreach (string tab in new[] { "Connections", "Models", "Answers", "Limits", "Library and search", "My voice" })
            {
                window.SelectTabForTests(tab);
                window.UpdateLayout();
                var tabs = (TabControl)window.FindName("SettingsTabs");
                Assert.Equal(tab, ((TabItem)tabs.SelectedItem).Header?.ToString());
            }

            window.SelectTabForTests("Answers");
            Assert.Contains("temperature not supported", window.PreviewTextForTests, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Research", window.UsedForAForTests, StringComparison.Ordinal);

            var keyBox = (PasswordBox)window.FindName("ConnectionKeyBox");
            Assert.True(string.IsNullOrEmpty(keyBox.Password));
            Assert.DoesNotContain("anthropic-secret", keyBox.Password, StringComparison.Ordinal);
            window.Close();
        });
    }

    private static AppSettings ReadyOpenAiSettings()
    {
        var settings = new AppSettings();
        settings.SetApiKey(AiProvider.OpenAi, "openai-secret");
        settings.EnsureConnections();
        settings.ModelBConnectionId = AiConnection.OpenAiId;
        settings.ModelBId = "gpt-4o";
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

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string LastBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        }
    }
}
