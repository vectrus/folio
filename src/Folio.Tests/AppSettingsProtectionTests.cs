using System.Text.Json;
using System.Windows;
using Folio.App;

namespace Folio.Tests;

public class AppSettingsProtectionTests
{
    [Fact]
    public void DamagedFile_LeavesSavedKeysRecoverable()
    {
        SettingsIsolation.ResetFolder();
        var saved = new AppSettings();
        saved.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        saved.SetApiKey(AiProvider.OpenAi, "openai-secret");
        saved.OllamaUrl = "http://127.0.0.1:11434";
        saved.Save();
        saved.ModelAId = "claude-sonnet-5-5";
        saved.Save();

        File.WriteAllText(AppSettings.SettingsPath, "{ this is not json");

        AppSettings loaded = AppSettings.Load();

        Assert.Equal("anthropic-secret", SecretStore.Unprotect(loaded.AnthropicApiKeyProtected));
        Assert.Equal("openai-secret", SecretStore.Unprotect(loaded.OpenAiApiKeyProtected));
        Assert.Contains("bak", AppSettings.LastLoadWarning, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(AppSettings.SettingsBackupPath) || File.Exists(AppSettings.SettingsPath));
    }

    [Fact]
    public void UnknownEnumValue_LeavesSavedKeysRecoverable()
    {
        SettingsIsolation.ResetFolder();
        var saved = new AppSettings();
        saved.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        saved.SetApiKey(AiProvider.OpenAi, "openai-secret");
        saved.Save();
        saved.MaxInputCharacters = 180_000;
        saved.Save();

        string json = File.ReadAllText(AppSettings.SettingsPath);
        json = json.Replace("\"Anthropic\"", "\"Gemini\"", StringComparison.Ordinal);
        File.WriteAllText(AppSettings.SettingsPath, json);

        AppSettings loaded = AppSettings.Load();

        Assert.Equal("anthropic-secret", SecretStore.Unprotect(loaded.AnthropicApiKeyProtected));
        Assert.Equal("openai-secret", SecretStore.Unprotect(loaded.OpenAiApiKeyProtected));
        Assert.Contains("bak", AppSettings.LastLoadWarning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InterruptedWrite_LeavesSavedKeysRecoverable()
    {
        SettingsIsolation.ResetFolder();
        var saved = new AppSettings();
        saved.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        saved.SetTavilyApiKey("tavily-secret");
        saved.Save();

        File.WriteAllText(AppSettings.SettingsTempPath, "{ \"AnthropicApiKeyProtected\": \"truncated");

        AppSettings loaded = AppSettings.Load();

        Assert.Equal("anthropic-secret", SecretStore.Unprotect(loaded.AnthropicApiKeyProtected));
        Assert.Equal("tavily-secret", SecretStore.Unprotect(loaded.TavilyApiKeyProtected));
        Assert.True(File.Exists(AppSettings.SettingsPath));
        string primary = File.ReadAllText(AppSettings.SettingsPath);
        Assert.Contains("AnthropicApiKeyProtected", primary, StringComparison.Ordinal);
    }

    [Fact]
    public void UnreadableFileWithoutBackup_IsKeptAndDefaultsAreNotSavedOverIt()
    {
        SettingsIsolation.ResetFolder();
        var saved = new AppSettings();
        saved.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        saved.Save();
        File.Delete(AppSettings.SettingsBackupPath);
        File.WriteAllText(AppSettings.SettingsPath, "not-json-at-all");

        AppSettings loaded = AppSettings.Load();

        Assert.True(string.IsNullOrEmpty(loaded.AnthropicApiKeyProtected));
        Assert.False(File.Exists(AppSettings.SettingsPath));
        string[] kept = Directory.GetFiles(SettingsIsolation.DirectoryPath, "settings.unreadable-*.json");
        Assert.Single(kept);
        Assert.Equal("not-json-at-all", File.ReadAllText(kept[0]));
        Assert.Contains("unreadable", AppSettings.LastLoadWarning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Tests_DoNotTouchTheRealSettingsFolder()
    {
        string real = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Folio");
        Assert.Equal(SettingsIsolation.DirectoryPath, AppSettings.SettingsDirectory);
        Assert.False(
            AppSettings.SettingsPath.StartsWith(real, StringComparison.OrdinalIgnoreCase));

        DateTime? before = Directory.Exists(real) ? Directory.GetLastWriteTimeUtc(real) : null;
        var settings = new AppSettings { OllamaUrl = "http://localhost:11434" };
        settings.Save();
        AppSettings.Load();
        DateTime? after = Directory.Exists(real) ? Directory.GetLastWriteTimeUtc(real) : null;
        Assert.Equal(before, after);
        Assert.StartsWith(SettingsIsolation.DirectoryPath, AppSettings.SettingsPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OpeningAndSavingSettingsWithoutChanges_KeepsEveryFieldIncludingOcr()
    {
        SettingsIsolation.ResetFolder();
        var original = new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelAId = "claude-sonnet-5-5",
            ModelBProvider = AiProvider.OpenAi,
            ModelBId = "gpt-4o",
            ModelCEnabled = true,
            ModelCProvider = AiProvider.OpenAi,
            ModelCId = "gpt-4.1",
            MaxInputCharacters = 150_000,
            MaxOutputTokens = 16_384,
            MaxOutputContinuations = 3,
            LibraryRootPath = Path.Combine(SettingsIsolation.DirectoryPath, "LibraryRoot"),
            OcrmypdfPath = @"C:\Tools\ocrmypdf.exe",
            OcrEngine = "ollama",
            MarkerPath = @"C:\Tools\marker_single.exe",
            OllamaUrl = "http://127.0.0.1:11435",
            OllamaVisionModel = "qwen2.5vl:7b",
            OcrExtractFigures = false,
            OcrLanguages = "eng+nld",
            OcrTessdataPath = @"C:\tessdata_best",
            ResearchPrimarySlot = ModelSlot.C,
            ResearchPartnerSlot = ModelSlot.A,
        };
        original.SetApiKey(AiProvider.Anthropic, "anthropic-secret");
        original.SetBraveApiKey("brave-secret");
        original.Save();
        string before = File.ReadAllText(AppSettings.SettingsPath);

        RunSta(() =>
        {
            var window = new SettingsWindow();
            AppSettings draft = window.BuildDraftSettings();
            Assert.Equal("http://127.0.0.1:11435", draft.OllamaUrl);
            Assert.Equal("ollama", draft.OcrEngine);
            Assert.Equal(@"C:\Tools\ocrmypdf.exe", draft.OcrmypdfPath);
            Assert.False(draft.OcrExtractFigures);
            window.PersistFromUi();
            window.Close();
        });

        AppSettings loaded = AppSettings.Load();
        Assert.Equal(original.OllamaUrl, loaded.OllamaUrl);
        Assert.Equal(original.OllamaVisionModel, loaded.OllamaVisionModel);
        Assert.Equal(original.OcrEngine, loaded.OcrEngine);
        Assert.Equal(original.OcrmypdfPath, loaded.OcrmypdfPath);
        Assert.Equal(original.MarkerPath, loaded.MarkerPath);
        Assert.Equal(original.OcrExtractFigures, loaded.OcrExtractFigures);
        Assert.Equal(original.OcrLanguages, loaded.OcrLanguages);
        Assert.Equal(original.OcrTessdataPath, loaded.OcrTessdataPath);
        Assert.Equal(original.LibraryRootPath, loaded.LibraryRootPath);
        Assert.Equal(original.ModelCEnabled, loaded.ModelCEnabled);
        Assert.Equal(original.ModelCId, loaded.ModelCId);
        Assert.Equal(original.ResearchPrimarySlot, loaded.ResearchPrimarySlot);
        Assert.Equal("anthropic-secret", SecretStore.Unprotect(loaded.AnthropicApiKeyProtected));
        Assert.Equal("brave-secret", SecretStore.Unprotect(loaded.BraveApiKeyProtected));
        Assert.Equal(original.MaxInputCharacters, loaded.MaxInputCharacters);

        using var beforeDoc = JsonDocument.Parse(before);
        using var afterDoc = JsonDocument.Parse(File.ReadAllText(AppSettings.SettingsPath));
        foreach (var property in beforeDoc.RootElement.EnumerateObject())
        {
            Assert.True(afterDoc.RootElement.TryGetProperty(property.Name, out var afterValue), property.Name);
            Assert.Equal(property.Value.ToString(), afterValue.ToString());
        }
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new Xunit.Sdk.XunitException(error.ToString());
        }
    }
}
