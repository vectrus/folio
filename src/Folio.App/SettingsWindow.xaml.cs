using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Folio.App.Ai;

namespace Folio.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private bool _suppressProviderEvents;

    public SettingsWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();

        ModelAProviderCombo.Items.Add(AiProvider.Anthropic);
        ModelAProviderCombo.Items.Add(AiProvider.OpenAi);
        ModelBProviderCombo.Items.Add(AiProvider.Anthropic);
        ModelBProviderCombo.Items.Add(AiProvider.OpenAi);
        ModelCProviderCombo.Items.Add(AiProvider.Anthropic);
        ModelCProviderCombo.Items.Add(AiProvider.OpenAi);

        _suppressProviderEvents = true;
        ModelAProviderCombo.SelectedItem = _settings.ModelAProvider;
        ModelBProviderCombo.SelectedItem = _settings.ModelBProvider;
        ModelCProviderCombo.SelectedItem = _settings.ModelCProvider;
        ModelCEnabledCheck.IsChecked = _settings.ModelCEnabled;
        SetComboText(ModelACombo, _settings.ResolveModelId(_settings.ModelAProvider, _settings.ModelAId));
        SetComboText(ModelBCombo, _settings.ResolveModelId(_settings.ModelBProvider, _settings.ModelBId));
        SetComboText(ModelCCombo, _settings.ResolveModelId(_settings.ModelCProvider, _settings.ModelCId));
        UpdateModelCEnabledUi();
        MaxInputBox.Text = _settings.ClampMaxInputCharacters().ToString();
        MaxOutputBox.Text = _settings.ClampMaxOutputTokens().ToString();
        ContinuationsBox.Text = _settings.ClampMaxOutputContinuations().ToString();
        LibraryRootBox.Text = _settings.LibraryRootPath ?? string.Empty;
        _suppressProviderEvents = false;

        ModelACombo.SelectionChanged += LimitsOrModels_Changed;
        ModelBCombo.SelectionChanged += LimitsOrModels_Changed;
        ModelCCombo.SelectionChanged += LimitsOrModels_Changed;
        ModelACombo.LostKeyboardFocus += (_, _) => UpdateOutputTokenCompatibilityWarning();
        ModelBCombo.LostKeyboardFocus += (_, _) => UpdateOutputTokenCompatibilityWarning();
        ModelCCombo.LostKeyboardFocus += (_, _) => UpdateOutputTokenCompatibilityWarning();

        StatusText.Text =
            $"Anthropic: {_settings.DescribeKeySource(AiProvider.Anthropic)} · " +
            $"OpenAI: {_settings.DescribeKeySource(AiProvider.OpenAi)} · " +
            $"Tavily: {_settings.DescribeTavilyKeySource()} · " +
            $"Brave: {_settings.DescribeBraveKeySource()}";

        UpdateOutputTokenCompatibilityWarning();

        Loaded += async (_, _) =>
        {
            if (_settings.HasApiKey(SelectedProvider(ModelAProviderCombo)))
            {
                await RefreshSlotAsync(ModelAProviderCombo, ModelACombo, silent: true);
            }

            if (_settings.HasApiKey(SelectedProvider(ModelBProviderCombo)))
            {
                await RefreshSlotAsync(ModelBProviderCombo, ModelBCombo, silent: true);
            }

            if (ModelCEnabledCheck.IsChecked == true &&
                _settings.HasApiKey(SelectedProvider(ModelCProviderCombo)))
            {
                await RefreshSlotAsync(ModelCProviderCombo, ModelCCombo, silent: true);
            }

            UpdateOutputTokenCompatibilityWarning();
        };
    }

    private static AiProvider SelectedProvider(ComboBox combo) =>
        combo.SelectedItem is AiProvider p ? p : AiProvider.Anthropic;

    private static string ComboText(ComboBox combo)
    {
        if (combo.SelectedItem is string s && !string.IsNullOrWhiteSpace(s))
        {
            return s.Trim();
        }

        return (combo.Text ?? string.Empty).Trim();
    }

    private static void SetComboText(ComboBox combo, string model)
    {
        EnsureInCombo(combo, model);
        combo.Text = model;
        combo.SelectedItem = model;
    }

    private static void EnsureInCombo(ComboBox combo, string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return;
        }

        if (!combo.Items.Cast<object>().Any(i =>
                string.Equals(i?.ToString(), model, StringComparison.OrdinalIgnoreCase)))
        {
            combo.Items.Insert(0, model);
        }
    }

    private void ModelAProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProviderEvents)
        {
            return;
        }

        string fallback = SelectedProvider(ModelAProviderCombo) == AiProvider.OpenAi
            ? AppSettings.DefaultOpenAiModel
            : AppSettings.DefaultAnthropicModel;
        ModelACombo.Items.Clear();
        SetComboText(ModelACombo, fallback);
        UpdateOutputTokenCompatibilityWarning();
        _ = RefreshSlotAsync(ModelAProviderCombo, ModelACombo, silent: true);
    }

    private void ModelBProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProviderEvents)
        {
            return;
        }

        string fallback = SelectedProvider(ModelBProviderCombo) == AiProvider.OpenAi
            ? AppSettings.DefaultOpenAiModel
            : AppSettings.DefaultAnthropicModel;
        ModelBCombo.Items.Clear();
        SetComboText(ModelBCombo, fallback);
        UpdateOutputTokenCompatibilityWarning();
        _ = RefreshSlotAsync(ModelBProviderCombo, ModelBCombo, silent: true);
    }

    private void ModelCProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProviderEvents)
        {
            return;
        }

        string fallback = SelectedProvider(ModelCProviderCombo) == AiProvider.OpenAi
            ? AppSettings.DefaultOpenAiModel
            : AppSettings.DefaultAnthropicModel;
        ModelCCombo.Items.Clear();
        SetComboText(ModelCCombo, fallback);
        UpdateOutputTokenCompatibilityWarning();
        _ = RefreshSlotAsync(ModelCProviderCombo, ModelCCombo, silent: true);
    }

    private void ModelCEnabled_Changed(object sender, RoutedEventArgs e)
    {
        UpdateModelCEnabledUi();
        UpdateOutputTokenCompatibilityWarning();
    }

    private void UpdateModelCEnabledUi()
    {
        bool enabled = ModelCEnabledCheck.IsChecked == true;
        ModelCHeader.IsEnabled = enabled;
        ModelCProviderLabel.IsEnabled = enabled;
        ModelCProviderCombo.IsEnabled = enabled;
        ModelCModelLabel.IsEnabled = enabled;
        ModelCCombo.IsEnabled = enabled;
        RefreshModelCButton.IsEnabled = enabled;
    }

    private void LimitsOrModels_Changed(object sender, TextChangedEventArgs e) =>
        UpdateOutputTokenCompatibilityWarning();

    private void LimitsOrModels_Changed(object sender, SelectionChangedEventArgs e) =>
        UpdateOutputTokenCompatibilityWarning();

    private void UpdateOutputTokenCompatibilityWarning()
    {
        if (OutputTokenCompatWarning is null || MaxOutputBox is null)
        {
            return;
        }

        int requested = ParseIntOr(MaxOutputBox.Text, _settings.ClampMaxOutputTokens());
        string? warning = AiModelLimits.DescribeOutputTokenCompatibility(
            SelectedProvider(ModelAProviderCombo),
            ComboText(ModelACombo),
            SelectedProvider(ModelBProviderCombo),
            ComboText(ModelBCombo),
            requested,
            ModelCEnabledCheck.IsChecked == true ? SelectedProvider(ModelCProviderCombo) : null,
            ModelCEnabledCheck.IsChecked == true ? ComboText(ModelCCombo) : null);

        if (string.IsNullOrWhiteSpace(warning))
        {
            OutputTokenCompatWarning.Text = string.Empty;
            OutputTokenCompatWarning.Visibility = Visibility.Collapsed;
            return;
        }

        OutputTokenCompatWarning.Text = warning;
        OutputTokenCompatWarning.Visibility = Visibility.Visible;
    }

    private async void RefreshModelA_Click(object sender, RoutedEventArgs e) =>
        await RefreshSlotAsync(ModelAProviderCombo, ModelACombo, silent: false);

    private async void RefreshModelB_Click(object sender, RoutedEventArgs e) =>
        await RefreshSlotAsync(ModelBProviderCombo, ModelBCombo, silent: false);

    private async void RefreshModelC_Click(object sender, RoutedEventArgs e) =>
        await RefreshSlotAsync(ModelCProviderCombo, ModelCCombo, silent: false);

    private async Task RefreshSlotAsync(ComboBox providerCombo, ComboBox modelCombo, bool silent)
    {
        AiProvider provider = SelectedProvider(providerCombo);
        string keep = ComboText(modelCombo);

        if (!silent)
        {
            StatusText.Text = $"Fetching {provider} models…";
            StatusText.Foreground = System.Windows.Media.Brushes.DimGray;
        }

        try
        {
            var draft = BuildDraftSettings();
            if (!draft.HasApiKey(provider))
            {
                throw new InvalidOperationException($"No API key for {provider}.");
            }

            IAiClient client = AiCoherenceService.CreateClient(draft, provider, keep);
            IReadOnlyList<string> models = await client.ListModelsAsync();

            modelCombo.Items.Clear();
            foreach (string id in models)
            {
                modelCombo.Items.Add(id);
            }

            if (!string.IsNullOrWhiteSpace(keep))
            {
                EnsureInCombo(modelCombo, keep);
                modelCombo.SelectedItem = models.FirstOrDefault(m =>
                    string.Equals(m, keep, StringComparison.OrdinalIgnoreCase)) ?? keep;
                modelCombo.Text = keep;
            }
            else if (models.Count > 0)
            {
                string pick = provider == AiProvider.Anthropic && models.Contains(AppSettings.DefaultAnthropicModel)
                    ? AppSettings.DefaultAnthropicModel
                    : provider == AiProvider.OpenAi && models.Contains(AppSettings.DefaultOpenAiModel)
                        ? AppSettings.DefaultOpenAiModel
                        : models[0];
                modelCombo.SelectedItem = pick;
                modelCombo.Text = pick;
            }

            UpdateOutputTokenCompatibilityWarning();

            if (!silent)
            {
                StatusText.Text = $"Loaded {models.Count} {provider} model(s).";
                StatusText.Foreground = System.Windows.Media.Brushes.DarkGreen;
            }
        }
        catch (Exception ex)
        {
            EnsureInCombo(modelCombo, keep);
            modelCombo.Text = keep;
            UpdateOutputTokenCompatibilityWarning();
            if (!silent)
            {
                StatusText.Text = ex.Message;
                StatusText.Foreground = System.Windows.Media.Brushes.DarkRed;
            }
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        StatusText.Text = "Testing…";
        try
        {
            var draft = BuildDraftSettings();
            var parts = new List<string>();

            if (draft.HasApiKey(AiProvider.Anthropic))
            {
                await AiCoherenceService.CreateClient(draft, AiProvider.Anthropic, AppSettings.DefaultAnthropicModel)
                    .TestConnectionAsync();
                parts.Add("Anthropic OK");
            }
            else
            {
                parts.Add("Anthropic missing");
            }

            if (draft.HasApiKey(AiProvider.OpenAi))
            {
                await AiCoherenceService.CreateClient(draft, AiProvider.OpenAi, AppSettings.DefaultOpenAiModel)
                    .TestConnectionAsync();
                parts.Add("OpenAI OK");
            }
            else
            {
                parts.Add("OpenAI missing");
            }

            StatusText.Text = string.Join(" · ", parts);
            StatusText.Foreground = System.Windows.Media.Brushes.DarkGreen;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            StatusText.Foreground = System.Windows.Media.Brushes.DarkRed;
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose library root folder",
        };

        if (!string.IsNullOrWhiteSpace(LibraryRootBox.Text))
        {
            dialog.InitialDirectory = LibraryRootBox.Text.Trim();
        }

        if (dialog.ShowDialog(this) == true)
        {
            LibraryRootBox.Text = dialog.FolderName;
        }
    }

    private void ResetLibrary_Click(object sender, RoutedEventArgs e)
    {
        LibraryRootBox.Text = string.Empty;
    }

    private AppSettings BuildDraftSettings()
    {
        var draft = new AppSettings
        {
            AnthropicApiKeyProtected = _settings.AnthropicApiKeyProtected,
            OpenAiApiKeyProtected = _settings.OpenAiApiKeyProtected,
            TavilyApiKeyProtected = _settings.TavilyApiKeyProtected,
            BraveApiKeyProtected = _settings.BraveApiKeyProtected,
            LibraryRootPath = LibraryRootBox.Text?.Trim() ?? string.Empty,
            ModelAProvider = SelectedProvider(ModelAProviderCombo),
            ModelAId = ComboText(ModelACombo),
            ModelBProvider = SelectedProvider(ModelBProviderCombo),
            ModelBId = ComboText(ModelBCombo),
            ModelCEnabled = ModelCEnabledCheck.IsChecked == true,
            ModelCProvider = SelectedProvider(ModelCProviderCombo),
            ModelCId = ComboText(ModelCCombo),
            MaxInputCharacters = ParseIntOr(MaxInputBox.Text, _settings.ClampMaxInputCharacters()),
            MaxOutputTokens = ParseIntOr(MaxOutputBox.Text, _settings.ClampMaxOutputTokens()),
            MaxOutputContinuations = ParseIntOr(ContinuationsBox.Text, _settings.ClampMaxOutputContinuations()),
        };

        if (!string.IsNullOrWhiteSpace(AnthropicKeyBox.Password))
        {
            draft.SetApiKey(AiProvider.Anthropic, AnthropicKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(OpenAiKeyBox.Password))
        {
            draft.SetApiKey(AiProvider.OpenAi, OpenAiKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(TavilyKeyBox.Password))
        {
            draft.SetTavilyApiKey(TavilyKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(BraveKeyBox.Password))
        {
            draft.SetBraveApiKey(BraveKeyBox.Password);
        }

        return draft;
    }

    private static int ParseIntOr(string? text, int fallback) =>
        int.TryParse(text?.Trim(), out int value) ? value : fallback;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.ModelAProvider = SelectedProvider(ModelAProviderCombo);
        _settings.ModelAId = ComboText(ModelACombo);
        _settings.ModelBProvider = SelectedProvider(ModelBProviderCombo);
        _settings.ModelBId = ComboText(ModelBCombo);
        _settings.ModelCEnabled = ModelCEnabledCheck.IsChecked == true;
        _settings.ModelCProvider = SelectedProvider(ModelCProviderCombo);
        _settings.ModelCId = ComboText(ModelCCombo);
        if (!_settings.ModelCEnabled)
        {
            _settings.ResearchPrimarySlot = _settings.NormalizeSlot(_settings.ResearchPrimarySlot);
            _settings.ResearchPartnerSlot = _settings.NormalizeSlot(_settings.ResearchPartnerSlot);
            _settings.RedTeamPrimarySlot = _settings.NormalizeSlot(_settings.RedTeamPrimarySlot);
            _settings.RedTeamPartnerSlot = _settings.NormalizeSlot(_settings.RedTeamPartnerSlot);
            _settings.BlogPrimarySlot = _settings.NormalizeSlot(_settings.BlogPrimarySlot);
            _settings.BlogPartnerSlot = _settings.NormalizeSlot(_settings.BlogPartnerSlot);
            _settings.SummarizePrimarySlot = _settings.NormalizeSlot(_settings.SummarizePrimarySlot);
            _settings.SummarizePartnerSlot = _settings.NormalizeSlot(_settings.SummarizePartnerSlot);
            _settings.CombineSlot = _settings.NormalizeSlot(_settings.CombineSlot);
            _settings.RememberResearchPair(_settings.ResearchPair());
            _settings.RememberRedTeamPair(_settings.RedTeamPair());
            _settings.RememberBlogPair(_settings.BlogPair());
            _settings.RememberSummarizePair(_settings.SummarizePair());
        }
        _settings.MaxInputCharacters = ParseIntOr(MaxInputBox.Text, _settings.ClampMaxInputCharacters());
        _settings.MaxOutputTokens = ParseIntOr(MaxOutputBox.Text, _settings.ClampMaxOutputTokens());
        _settings.MaxOutputContinuations = ParseIntOr(ContinuationsBox.Text, _settings.ClampMaxOutputContinuations());
        _settings.LibraryRootPath = LibraryRootBox.Text?.Trim() ?? string.Empty;

        // Normalize into clamped ranges before persist.
        _settings.MaxInputCharacters = _settings.ClampMaxInputCharacters();
        _settings.MaxOutputTokens = _settings.ClampMaxOutputTokens();
        _settings.MaxOutputContinuations = _settings.ClampMaxOutputContinuations();

        if (!string.IsNullOrWhiteSpace(AnthropicKeyBox.Password))
        {
            _settings.SetApiKey(AiProvider.Anthropic, AnthropicKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(OpenAiKeyBox.Password))
        {
            _settings.SetApiKey(AiProvider.OpenAi, OpenAiKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(TavilyKeyBox.Password))
        {
            _settings.SetTavilyApiKey(TavilyKeyBox.Password);
        }

        if (!string.IsNullOrWhiteSpace(BraveKeyBox.Password))
        {
            _settings.SetBraveApiKey(BraveKeyBox.Password);
        }

        _settings.Save();
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
