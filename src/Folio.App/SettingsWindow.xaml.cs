using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Folio.App.Ai;
using Folio.App.Theme;

namespace Folio.App;

public partial class SettingsWindow : Window
{
    private readonly MyVoicePanel _myVoice = new();
    private bool _syncingSections;
    private readonly AppSettings _settings;
    private bool _suppressEvents;
    private bool _removeConnectionKey;
    private bool _removeTavilyKey;
    private bool _removeBraveKey;
    private bool _removeOpenAlexKey;
    private int _refreshA;
    private int _refreshB;
    private int _refreshC;

    /// <summary>Tests set this so opening Settings never calls a live model API.</summary>
    internal static bool SuppressNetworkRefreshForTests { get; set; }

    public SettingsWindow()
    {
        InitializeComponent();
        MyVoiceHost.Content = _myVoice;
        Closed += (_, _) => _myVoice.StopRecordingWithoutKeeping();
        if (Application.Current is not null)
        {
            FolioTheme.Apply(this);
        }

        _settings = AppSettings.Load();
        _settings.EnsureConnections();

        _suppressEvents = true;
        FillKindCombo();
        FillHeaderCombo();
        FillEffortCombos();
        FillTemperatureCombos();
        FillPreviewCombos();
        BindFromSettings();
        _suppressEvents = false;
        SectionList.SelectedIndex = 0;
        RefreshExplanations();

        if (!string.IsNullOrWhiteSpace(AppSettings.LastLoadWarning))
        {
            StatusText.Text = AppSettings.LastLoadWarning;
            StatusText.Foreground = System.Windows.Media.Brushes.DarkRed;
        }

        Loaded += async (_, _) =>
        {
            if (SuppressNetworkRefreshForTests)
            {
                return;
            }

            await RefreshSlotAsync(ModelSlot.A, silent: true);
            await RefreshSlotAsync(ModelSlot.B, silent: true);
            if (ModelCEnabledCheck.IsChecked == true)
            {
                await RefreshSlotAsync(ModelSlot.C, silent: true);
            }
        };
    }

    /// <summary>Opens the page where the person records their voice.</summary>
    public void ShowMyVoice(string language)
    {
        SectionList.SelectedIndex = SettingsTabs.Items.IndexOf(MyVoiceTab);
        _myVoice.ShowLanguage(language);
    }

    internal MyVoicePanel MyVoiceForTests => _myVoice;

    internal void SelectTabForTests(string header)
    {
        foreach (TabItem tab in SettingsTabs.Items)
        {
            if (string.Equals(tab.Header?.ToString(), header, StringComparison.Ordinal))
            {
                SettingsTabs.SelectedItem = tab;
                SectionList.SelectedIndex = SettingsTabs.SelectedIndex;
                return;
            }
        }
    }

    internal string PreviewTextForTests => PreviewText.Text ?? string.Empty;

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSections || SectionList is null || SectionList.SelectedIndex < 0)
        {
            return;
        }

        _syncingSections = true;
        SettingsTabs.SelectedIndex = SectionList.SelectedIndex;
        _syncingSections = false;
    }

    private void SettingsTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSections || !ReferenceEquals(e.Source, SettingsTabs))
        {
            return;
        }

        _syncingSections = true;
        SectionList.SelectedIndex = SettingsTabs.SelectedIndex;
        _syncingSections = false;
    }

    internal string UsedForAForTests => UsedForA.Text ?? string.Empty;

    private void FillKindCombo()
    {
        ConnectionKindCombo.Items.Clear();
        foreach (AiConnectionKind kind in Enum.GetValues<AiConnectionKind>())
        {
            ConnectionKindCombo.Items.Add(kind);
        }
    }

    private void FillHeaderCombo()
    {
        ConnectionHeaderCombo.Items.Clear();
        ConnectionHeaderCombo.Items.Add(AiKeyHeaderStyle.None);
        ConnectionHeaderCombo.Items.Add(AiKeyHeaderStyle.Bearer);
        ConnectionHeaderCombo.Items.Add(AiKeyHeaderStyle.AnthropicApiKey);
    }

    private void FillEffortCombos()
    {
        foreach (ComboBox combo in new[] { ModelAEffortCombo, ModelBEffortCombo, ModelCEffortCombo })
        {
            combo.Items.Clear();
            combo.Items.Add(EffortLevel.ModelDefault);
            combo.Items.Add(EffortLevel.Low);
            combo.Items.Add(EffortLevel.Medium);
            combo.Items.Add(EffortLevel.High);
        }
    }

    private void FillTemperatureCombos()
    {
        foreach (ComboBox combo in new[]
                 {
                     CheckTemperatureCombo, SummarizeTemperatureCombo, ResearchTemperatureCombo,
                     IdeasTemperatureCombo, WriteTemperatureCombo, DiscussTemperatureCombo,
                 })
        {
            combo.Items.Clear();
            foreach (TemperatureChoice choice in Enum.GetValues<TemperatureChoice>())
            {
                combo.Items.Add(choice);
            }
        }
    }

    private void FillPreviewCombos()
    {
        PreviewActivityCombo.Items.Clear();
        foreach (AiActivity activity in Enum.GetValues<AiActivity>())
        {
            PreviewActivityCombo.Items.Add(activity);
        }

        PreviewActivityCombo.SelectedItem = AiActivity.Discuss;
        PreviewSlotCombo.Items.Clear();
        PreviewSlotCombo.Items.Add(ModelSlot.A);
        PreviewSlotCombo.Items.Add(ModelSlot.B);
        PreviewSlotCombo.SelectedItem = ModelSlot.A;
    }

    private void BindFromSettings()
    {
        RefreshConnectionList(selectId: _settings.Connections.FirstOrDefault()?.Id);
        FillConnectionCombos();
        ModelCEnabledCheck.IsChecked = _settings.ModelCEnabled;
        SetComboText(ModelACombo, _settings.ModelIdOf(ModelSlot.A));
        SetComboText(ModelBCombo, _settings.ModelIdOf(ModelSlot.B));
        SetComboText(ModelCCombo, _settings.ModelIdOf(ModelSlot.C));
        ModelAEffortCombo.SelectedItem = _settings.ModelAEffort;
        ModelBEffortCombo.SelectedItem = _settings.ModelBEffort;
        ModelCEffortCombo.SelectedItem = _settings.ModelCEffort;
        ModelAOutputBox.Text = _settings.SlotMaxOutputTokens(ModelSlot.A).ToString();
        ModelBOutputBox.Text = _settings.SlotMaxOutputTokens(ModelSlot.B).ToString();
        ModelCOutputBox.Text = _settings.SlotMaxOutputTokens(ModelSlot.C).ToString();
        ModelAContextBox.Text = _settings.ModelAContextTokens.ToString();
        ModelBContextBox.Text = _settings.ModelBContextTokens.ToString();
        ModelCContextBox.Text = _settings.ModelCContextTokens.ToString();
        CheckTemperatureCombo.SelectedItem = _settings.CheckCritiqueTemperature;
        SummarizeTemperatureCombo.SelectedItem = _settings.SummarizeCombineTemperature;
        ResearchTemperatureCombo.SelectedItem = _settings.ResearchTemperature;
        IdeasTemperatureCombo.SelectedItem = _settings.IdeasTemperature;
        WriteTemperatureCombo.SelectedItem = _settings.WriteTemperature;
        DiscussTemperatureCombo.SelectedItem = _settings.DiscussTemperature;
        CheckCustomBox.Text = _settings.CheckCritiqueCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SummarizeCustomBox.Text = _settings.SummarizeCombineCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ResearchCustomBox.Text = _settings.ResearchCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IdeasCustomBox.Text = _settings.IdeasCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        WriteCustomBox.Text = _settings.WriteCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        DiscussCustomBox.Text = _settings.DiscussCustomTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MaxInputBox.Text = _settings.ClampMaxInputCharacters().ToString();
        MaxOutputBox.Text = _settings.ClampMaxOutputTokens().ToString();
        ContinuationsBox.Text = _settings.ClampMaxOutputContinuations().ToString();
        LibraryRootBox.Text = _settings.LibraryRootPath ?? string.Empty;
        TavilyKeyStatus.Text = "Tavily: " + _settings.DescribeTavilyKeySource();
        BraveKeyStatus.Text = "Brave: " + _settings.DescribeBraveKeySource();
        OpenAlexKeyStatus.Text = "OpenAlex: " + _settings.DescribeOpenAlexKeySource();
        UpdateModelCEnabledUi();
    }

    private void RefreshConnectionList(string? selectId)
    {
        ConnectionList.Items.Clear();
        foreach (AiConnection connection in _settings.Connections)
        {
            ConnectionList.Items.Add(new ConnectionRow(connection, DescribeConnectionStatus(connection)));
        }

        if (selectId is not null)
        {
            for (int i = 0; i < ConnectionList.Items.Count; i++)
            {
                if (ConnectionList.Items[i] is ConnectionRow row &&
                    string.Equals(row.Connection.Id, selectId, StringComparison.OrdinalIgnoreCase))
                {
                    ConnectionList.SelectedIndex = i;
                    break;
                }
            }
        }

        if (ConnectionList.SelectedItem is null && ConnectionList.Items.Count > 0)
        {
            ConnectionList.SelectedIndex = 0;
        }

        BindSelectedConnection();
    }

    private void FillConnectionCombos()
    {
        FillOneConnectionCombo(ModelAConnectionCombo, _settings.ModelAConnectionId);
        FillOneConnectionCombo(ModelBConnectionCombo, _settings.ModelBConnectionId);
        FillOneConnectionCombo(ModelCConnectionCombo, _settings.ModelCConnectionId);
    }

    private void FillOneConnectionCombo(ComboBox combo, string selectedId)
    {
        combo.Items.Clear();
        foreach (AiConnection connection in _settings.Connections)
        {
            combo.Items.Add(new ConnectionRow(connection, DescribeConnectionStatus(connection)));
        }

        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ConnectionRow row &&
                string.Equals(row.Connection.Id, selectedId, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private string DescribeConnectionStatus(AiConnection connection)
    {
        if (string.IsNullOrWhiteSpace(connection.BaseAddress))
        {
            return "Needs an address";
        }

        if (connection.NeedsApiKey && string.IsNullOrWhiteSpace(_settings.GetApiKey(connection)))
        {
            return "Needs a key";
        }

        string local = connection.Kind == AiConnectionKind.Ollama || AppSettings.IsLoopbackAddress(connection.BaseAddress)
            ? " · this computer"
            : string.Empty;
        return "Ready" + local;
    }

    private AiConnection? SelectedConnection() =>
        ConnectionList.SelectedItem is ConnectionRow row ? row.Connection : null;

    private void BindSelectedConnection()
    {
        AiConnection? connection = SelectedConnection();
        if (connection is null)
        {
            return;
        }

        bool previous = _suppressEvents;
        _suppressEvents = true;
        ConnectionNameBox.Text = connection.Name;
        ConnectionKindCombo.SelectedItem = connection.Kind;
        ConnectionKindCombo.IsEnabled = !connection.IsBuiltIn;
        ConnectionAddressBox.Text = connection.BaseAddress;
        ConnectionEnvBox.Text = connection.EnvironmentVariableName;
        ConnectionHeaderCombo.SelectedItem = connection.KeyHeaderStyle;
        ConnectionKeyBox.Password = string.Empty;
        _removeConnectionKey = false;
        bool hasKey = !string.IsNullOrWhiteSpace(_settings.GetApiKey(connection));
        ConnectionKeyStatus.Text = hasKey
            ? "A key is saved. It is not shown."
            : connection.NeedsApiKey ? "No key saved." : "This connection does not need a key.";
        ConnectionStatusText.Text = connection.Name + ": " + DescribeConnectionStatus(connection);
        _suppressEvents = previous;
    }

    private void ApplySelectedConnectionFields()
    {
        AiConnection? connection = SelectedConnection();
        if (connection is null)
        {
            return;
        }

        connection.Name = string.IsNullOrWhiteSpace(ConnectionNameBox.Text) ? connection.Name : ConnectionNameBox.Text.Trim();
        if (!connection.IsBuiltIn && ConnectionKindCombo.SelectedItem is AiConnectionKind kind)
        {
            connection.Kind = kind;
        }

        connection.BaseAddress = ConnectionAddressBox.Text?.Trim() ?? string.Empty;
        connection.EnvironmentVariableName = ConnectionEnvBox.Text?.Trim() ?? string.Empty;
        if (ConnectionHeaderCombo.SelectedItem is AiKeyHeaderStyle header)
        {
            connection.KeyHeaderStyle = header;
        }

        if (!string.IsNullOrWhiteSpace(ConnectionKeyBox.Password))
        {
            _settings.SetConnectionApiKey(connection, ConnectionKeyBox.Password);
            ConnectionKeyBox.Password = string.Empty;
        }
        else if (_removeConnectionKey)
        {
            _settings.SetConnectionApiKey(connection, string.Empty);
            _removeConnectionKey = false;
        }

        if (connection.Kind == AiConnectionKind.Ollama && !string.IsNullOrWhiteSpace(connection.BaseAddress))
        {
            _settings.OllamaUrl = connection.BaseAddress;
        }
    }

    private void ConnectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }

        BindSelectedConnection();
    }

    private void ConnectionField_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }

        ApplySelectedConnectionFields();
        RefreshConnectionList(SelectedConnection()?.Id);
        RefreshExplanations();
    }

    private void ConnectionKind_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ConnectionField_Changed(sender, e);

    private void ConnectionHeader_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ConnectionField_Changed(sender, e);

    private void AddConnection_Click(object sender, RoutedEventArgs e)
    {
        ApplyDraftToSettings();
        var created = new AiConnection
        {
            Id = AiConnection.NewCustomId(),
            Name = "Guidance AI (company)",
            Kind = AiConnectionKind.Guidance,
            BaseAddress = string.Empty,
            KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
        };
        _settings.Connections.Add(created);
        RefreshConnectionList(created.Id);
        FillConnectionCombos();
        StatusText.Text = "New connection added. Enter its address and key, then Save.";
    }

    private void RemoveConnection_Click(object sender, RoutedEventArgs e)
    {
        ApplyDraftToSettings();
        AiConnection? connection = SelectedConnection();
        if (connection is null)
        {
            return;
        }

        IReadOnlyList<ModelSlot> used = _settings.SlotsUsingConnection(connection.Id);
        string? replacement = null;
        if (used.Count > 0)
        {
            AiConnection? other = _settings.Connections.FirstOrDefault(c =>
                !string.Equals(c.Id, connection.Id, StringComparison.OrdinalIgnoreCase));
            if (other is null)
            {
                MessageBox.Show(this, "No other connection is available for those slots.", "Settings");
                return;
            }

            MessageBoxResult confirmUsed = MessageBox.Show(
                this,
                "Slots " + string.Join(", ", used.Select(s => s.Letter())) +
                " use " + connection.Name + ". They will move to " + other.Name + ". Continue?",
                "Settings",
                MessageBoxButton.YesNo);
            if (confirmUsed != MessageBoxResult.Yes)
            {
                return;
            }

            replacement = other.Id;
        }

        MessageBoxResult confirm = MessageBox.Show(
            this,
            "Remove " + connection.Name + "? Its saved key will also be removed.",
            "Settings",
            MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (!_settings.TryRemoveConnection(connection.Id, replacement, out string error))
        {
            MessageBox.Show(this, error, "Settings");
            return;
        }

        RefreshConnectionList(_settings.Connections.FirstOrDefault()?.Id);
        FillConnectionCombos();
        RefreshExplanations();
    }

    internal bool TryRemoveConnectionForTests(string connectionId, string? replacementId, out string error) =>
        _settings.TryRemoveConnection(connectionId, replacementId, out error);

    private void ReplaceConnectionKey_Click(object sender, RoutedEventArgs e) => ConnectionKeyBox.Focus();

    private void RemoveConnectionKey_Click(object sender, RoutedEventArgs e)
    {
        _removeConnectionKey = true;
        ConnectionKeyBox.Password = string.Empty;
        ConnectionKeyStatus.Text = "The key will be removed when you save.";
    }

    private void ReplaceTavilyKey_Click(object sender, RoutedEventArgs e) => TavilyKeyBox.Focus();

    private void RemoveTavilyKey_Click(object sender, RoutedEventArgs e)
    {
        _removeTavilyKey = true;
        TavilyKeyBox.Password = string.Empty;
        TavilyKeyStatus.Text = "The Tavily key will be removed when you save.";
    }

    private void ReplaceBraveKey_Click(object sender, RoutedEventArgs e) => BraveKeyBox.Focus();

    private void RemoveBraveKey_Click(object sender, RoutedEventArgs e)
    {
        _removeBraveKey = true;
        BraveKeyBox.Password = string.Empty;
        BraveKeyStatus.Text = "The Brave key will be removed when you save.";
    }

    private void ReplaceOpenAlexKey_Click(object sender, RoutedEventArgs e) => OpenAlexKeyBox.Focus();

    private void RemoveOpenAlexKey_Click(object sender, RoutedEventArgs e)
    {
        _removeOpenAlexKey = true;
        OpenAlexKeyBox.Password = string.Empty;
        OpenAlexKeyStatus.Text = "The OpenAlex key will be removed when you save.";
    }

    private static string ComboText(ComboBox combo)
    {
        string typed = (combo.Text ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(typed))
        {
            return RawModelId(typed);
        }

        if (combo.SelectedItem is string s && !string.IsNullOrWhiteSpace(s))
        {
            return RawModelId(s);
        }

        return string.Empty;
    }

    internal static string RawModelId(string value)
    {
        string trimmed = value.Trim();
        int cut = trimmed.IndexOf(" · ", StringComparison.Ordinal);
        return cut > 0 ? trimmed[..cut] : trimmed;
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
                string.Equals(RawModelId(i?.ToString() ?? string.Empty), model, StringComparison.OrdinalIgnoreCase)))
        {
            combo.Items.Insert(0, model);
        }
    }

    private void ModelAConnection_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SlotConnectionChanged(ModelSlot.A, ModelAConnectionCombo, ModelACombo);

    private void ModelBConnection_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SlotConnectionChanged(ModelSlot.B, ModelBConnectionCombo, ModelBCombo);

    private void ModelCConnection_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SlotConnectionChanged(ModelSlot.C, ModelCConnectionCombo, ModelCCombo);

    private void SlotConnectionChanged(ModelSlot slot, ComboBox connectionCombo, ComboBox modelCombo)
    {
        if (_suppressEvents || connectionCombo.SelectedItem is not ConnectionRow row)
        {
            return;
        }

        _settings.SetConnectionId(slot, row.Connection.Id);
        string fallback = row.Connection.Kind == AiConnectionKind.OpenAi
            ? AppSettings.DefaultOpenAiModel
            : row.Connection.Kind == AiConnectionKind.Anthropic
                ? AppSettings.DefaultAnthropicModel
                : ComboText(modelCombo);
        if (string.IsNullOrWhiteSpace(ComboText(modelCombo)) ||
            row.Connection.Kind is AiConnectionKind.OpenAi or AiConnectionKind.Anthropic)
        {
            modelCombo.Items.Clear();
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                SetComboText(modelCombo, fallback);
            }
        }

        RefreshExplanations();
        if (!SuppressNetworkRefreshForTests)
        {
            _ = RefreshSlotAsync(slot, silent: true);
        }
    }

    private void ModelCEnabled_Changed(object sender, RoutedEventArgs e)
    {
        UpdateModelCEnabledUi();
        if (!_suppressEvents)
        {
            RefreshExplanations();
        }
    }

    private void UpdateModelCEnabledUi()
    {
        bool enabled = ModelCEnabledCheck.IsChecked == true;
        ModelCPanel.IsEnabled = enabled;
        ModelCPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LimitsOrModels_Changed(object sender, TextChangedEventArgs e) =>
        UpdateOutputTokenCompatibilityWarning();

    private void SlotOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!_suppressEvents)
        {
            RefreshExplanations();
        }
    }

    private void AnswerOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressEvents)
        {
            RefreshExplanations();
        }
    }

    private void AnswerOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!_suppressEvents)
        {
            RefreshExplanations();
        }
    }

    private void RefreshExplanations()
    {
        if (UsedForA is null)
        {
            return;
        }

        ApplyDraftToSettings();
        UsedForA.Text = "Used for: " + _settings.DescribeUsedFor(ModelSlot.A);
        UsedForB.Text = "Used for: " + _settings.DescribeUsedFor(ModelSlot.B);
        UsedForC.Text = "Used for: " + _settings.DescribeUsedFor(ModelSlot.C);
        UpdateSlotSupport(ModelSlot.A, ModelAEffortCombo, ModelAEffortReason, ModelAContextPanel);
        UpdateSlotSupport(ModelSlot.B, ModelBEffortCombo, ModelBEffortReason, ModelBContextPanel);
        UpdateSlotSupport(ModelSlot.C, ModelCEffortCombo, ModelCEffortReason, ModelCContextPanel);
        PairIndependenceWarning.Text = DescribePairIndependence();
        UpdatePreview();
        UpdateOutputTokenCompatibilityWarning();
    }

    private void UpdateSlotSupport(ModelSlot slot, ComboBox effortCombo, TextBlock reason, StackPanel contextPanel)
    {
        AiConnection connection = _settings.ConnectionOf(slot);
        bool effort = AiRequestRules.SupportsEffort(connection.Kind, _settings.ModelIdOf(slot));
        effortCombo.IsEnabled = effort;
        reason.Text = effort ? string.Empty : "This model does not support effort, so Folio sends the model default.";
        contextPanel.Visibility = connection.Kind == AiConnectionKind.Ollama ? Visibility.Visible : Visibility.Collapsed;
    }

    private string DescribePairIndependence()
    {
        var notes = new List<string>();
        CheckPair(_settings.ResearchPair(), "Research", notes);
        CheckPair(_settings.RedTeamPair(), "Red-team", notes);
        if (_settings.BlogUsesSecondModel)
        {
            CheckPair(_settings.BlogPair(), "Blog", notes);
        }

        CheckPair(_settings.SummarizePair(), "Summarize", notes);
        return string.Join(" ", notes);
    }

    private void CheckPair(ModelPair pair, string name, List<string> notes)
    {
        if (string.Equals(_settings.ConnectionIdOf(pair.Primary), _settings.ConnectionIdOf(pair.Partner), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_settings.ModelIdOf(pair.Primary), _settings.ModelIdOf(pair.Partner), StringComparison.OrdinalIgnoreCase))
        {
            notes.Add(name + " uses the same connection and model for both roles, so the check is not independent.");
        }
    }

    private void UpdatePreview()
    {
        AiActivity activity = PreviewActivityCombo.SelectedItem is AiActivity a ? a : AiActivity.Discuss;
        ModelSlot slot = PreviewSlotCombo.SelectedItem is ModelSlot s ? s : ModelSlot.A;
        PreviewText.Text = _settings.DescribeRequestPreview(slot, activity);
        AiResolvedRequest resolved = _settings.ResolveRequest(slot, activity);
        TemperatureSupportText.Text = resolved.Temperature is null
            ? "Temperature: " + resolved.TemperatureNote
            : "Temperature will be sent.";
    }

    private void UpdateOutputTokenCompatibilityWarning()
    {
        if (OutputTokenCompatWarning is null || MaxOutputBox is null)
        {
            return;
        }

        int requested = ParseIntOr(MaxOutputBox.Text, _settings.ClampMaxOutputTokens());
        string? warning = AiModelLimits.DescribeOutputTokenCompatibility(
            _settings.ProviderOf(ModelSlot.A),
            ComboText(ModelACombo),
            _settings.ProviderOf(ModelSlot.B),
            ComboText(ModelBCombo),
            requested,
            ModelCEnabledCheck.IsChecked == true ? _settings.ProviderOf(ModelSlot.C) : null,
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
        await RefreshSlotAsync(ModelSlot.A, silent: false);

    private async void RefreshModelB_Click(object sender, RoutedEventArgs e) =>
        await RefreshSlotAsync(ModelSlot.B, silent: false);

    private async void RefreshModelC_Click(object sender, RoutedEventArgs e) =>
        await RefreshSlotAsync(ModelSlot.C, silent: false);

    private async Task RefreshSlotAsync(ModelSlot slot, bool silent)
    {
        ComboBox modelCombo = slot switch
        {
            ModelSlot.B => ModelBCombo,
            ModelSlot.C => ModelCCombo,
            _ => ModelACombo,
        };
        string keep = ComboText(modelCombo);
        int token = slot switch
        {
            ModelSlot.B => ++_refreshB,
            ModelSlot.C => ++_refreshC,
            _ => ++_refreshA,
        };

        if (!silent)
        {
            StatusText.Text = "Fetching models…";
            StatusText.Foreground = System.Windows.Media.Brushes.DimGray;
        }

        try
        {
            ApplyDraftToSettings();
            IAiClient client = AiClients.Create(_settings, slot, AiActivity.Discuss);
            IReadOnlyList<string> models;
            if (_settings.ConnectionOf(slot).Kind == AiConnectionKind.Ollama && client is OllamaClient ollama)
            {
                IReadOnlyList<OllamaModelInfo> info = await ollama.ListModelInfoAsync();
                models = info.Select(m => m.DisplayName).ToList();
                OllamaModelInfo? match = info.FirstOrDefault(m =>
                    string.Equals(m.Name, keep, StringComparison.OrdinalIgnoreCase));
                if (match is not null && match.MaxContextTokens > 0)
                {
                    int current = ParseIntOr(ContextBox(slot).Text, 16_384);
                    if (current > match.MaxContextTokens)
                    {
                        ContextBox(slot).Text = match.MaxContextTokens.ToString();
                    }
                }
            }
            else
            {
                models = await client.ListModelsAsync();
            }

            if (!IsCurrentRefresh(slot, token))
            {
                return;
            }

            modelCombo.Items.Clear();
            foreach (string id in models)
            {
                modelCombo.Items.Add(id);
            }

            if (!string.IsNullOrWhiteSpace(keep))
            {
                EnsureInCombo(modelCombo, keep);
                modelCombo.Text = keep;
            }
            else if (models.Count > 0)
            {
                modelCombo.Text = RawModelId(models[0]);
            }

            if (!silent)
            {
                StatusText.Text = $"Loaded {models.Count} model(s).";
                StatusText.Foreground = System.Windows.Media.Brushes.DarkGreen;
            }
        }
        catch (Exception ex)
        {
            if (!IsCurrentRefresh(slot, token))
            {
                return;
            }

            EnsureInCombo(modelCombo, keep);
            modelCombo.Text = keep;
            if (!silent)
            {
                StatusText.Text = ex.Message;
                StatusText.Foreground = System.Windows.Media.Brushes.DarkRed;
            }
        }
    }

    private bool IsCurrentRefresh(ModelSlot slot, int token) => slot switch
    {
        ModelSlot.B => token == _refreshB,
        ModelSlot.C => token == _refreshC,
        _ => token == _refreshA,
    };

    private TextBox ContextBox(ModelSlot slot) => slot switch
    {
        ModelSlot.B => ModelBContextBox,
        ModelSlot.C => ModelCContextBox,
        _ => ModelAContextBox,
    };

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (SuppressNetworkRefreshForTests)
        {
            StatusText.Text = "Network tests are off in this session.";
            return;
        }

        TestButton.IsEnabled = false;
        StatusText.Text = "Testing…";
        try
        {
            ApplyDraftToSettings();
            AiConnection? connection = SelectedConnection();
            if (connection is null)
            {
                throw new InvalidOperationException("Select a connection first.");
            }

            ModelSlot slot = _settings.ConfiguredSlots()
                .FirstOrDefault(s => string.Equals(_settings.ConnectionIdOf(s), connection.Id, StringComparison.OrdinalIgnoreCase));
            if (!_settings.ConfiguredSlots().Any(s => string.Equals(_settings.ConnectionIdOf(s), connection.Id, StringComparison.OrdinalIgnoreCase)))
            {
                slot = ModelSlot.A;
                string previous = _settings.ModelAConnectionId;
                string previousModel = _settings.ModelAId;
                _settings.ModelAConnectionId = connection.Id;
                try
                {
                    await TestConnectionAsync(connection, slot);
                }
                finally
                {
                    _settings.ModelAConnectionId = previous;
                    _settings.ModelAId = previousModel;
                }
            }
            else
            {
                await TestConnectionAsync(connection, slot);
            }

            StatusText.Text = connection.Name + " OK";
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

    private async Task TestConnectionAsync(AiConnection connection, ModelSlot slot)
    {
        IAiClient client = AiClients.Create(_settings, slot, AiActivity.Discuss);
        try
        {
            await client.TestConnectionAsync();
        }
        catch (Exception listError)
        {
            MessageBoxResult offer = MessageBox.Show(
                this,
                connection.Name + " did not return a model list (" + listError.Message +
                "). Send a very short real request instead? This may cost a little.",
                "Settings",
                MessageBoxButton.YesNo);
            if (offer != MessageBoxResult.Yes)
            {
                throw;
            }

            _ = await client.CompleteAsync("Reply with OK.", "OK");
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

    internal AppSettings BuildDraftSettings()
    {
        ApplyDraftToSettings();
        return _settings.Clone();
    }

    private void ApplyDraftToSettings()
    {
        ApplySelectedConnectionFields();
        _settings.LibraryRootPath = LibraryRootBox.Text?.Trim() ?? string.Empty;
        _settings.ModelCEnabled = ModelCEnabledCheck.IsChecked == true;
        if (ModelAConnectionCombo.SelectedItem is ConnectionRow a)
        {
            _settings.ModelAConnectionId = a.Connection.Id;
        }

        if (ModelBConnectionCombo.SelectedItem is ConnectionRow b)
        {
            _settings.ModelBConnectionId = b.Connection.Id;
        }

        if (ModelCConnectionCombo.SelectedItem is ConnectionRow c)
        {
            _settings.ModelCConnectionId = c.Connection.Id;
        }

        _settings.ModelAId = ComboText(ModelACombo);
        _settings.ModelBId = ComboText(ModelBCombo);
        _settings.ModelCId = ComboText(ModelCCombo);
        _settings.ModelAEffort = SelectedEffort(ModelAEffortCombo);
        _settings.ModelBEffort = SelectedEffort(ModelBEffortCombo);
        _settings.ModelCEffort = SelectedEffort(ModelCEffortCombo);
        _settings.ModelAContextTokens = ParseIntOr(ModelAContextBox.Text, 16_384);
        _settings.ModelBContextTokens = ParseIntOr(ModelBContextBox.Text, 16_384);
        _settings.ModelCContextTokens = ParseIntOr(ModelCContextBox.Text, 16_384);
        _settings.CheckCritiqueTemperature = SelectedTemperature(CheckTemperatureCombo);
        _settings.SummarizeCombineTemperature = SelectedTemperature(SummarizeTemperatureCombo);
        _settings.ResearchTemperature = SelectedTemperature(ResearchTemperatureCombo);
        _settings.IdeasTemperature = SelectedTemperature(IdeasTemperatureCombo);
        _settings.WriteTemperature = SelectedTemperature(WriteTemperatureCombo);
        _settings.DiscussTemperature = SelectedTemperature(DiscussTemperatureCombo);
        _settings.CheckCritiqueCustomTemperature = ParseDoubleOr(CheckCustomBox.Text, 0.2);
        _settings.SummarizeCombineCustomTemperature = ParseDoubleOr(SummarizeCustomBox.Text, 0.2);
        _settings.ResearchCustomTemperature = ParseDoubleOr(ResearchCustomBox.Text, 0.2);
        _settings.IdeasCustomTemperature = ParseDoubleOr(IdeasCustomBox.Text, 0.2);
        _settings.WriteCustomTemperature = ParseDoubleOr(WriteCustomBox.Text, 0.2);
        _settings.DiscussCustomTemperature = ParseDoubleOr(DiscussCustomBox.Text, 0.2);
        _settings.MaxInputCharacters = ParseIntOr(MaxInputBox.Text, _settings.ClampMaxInputCharacters());
        _settings.MaxOutputTokens = ParseIntOr(MaxOutputBox.Text, _settings.ClampMaxOutputTokens());
        _settings.MaxOutputContinuations = ParseIntOr(ContinuationsBox.Text, _settings.ClampMaxOutputContinuations());
        int globalOutput = _settings.ClampMaxOutputTokens();
        _settings.ModelAMaxOutputTokens = ZeroIfGlobal(ParseIntOr(ModelAOutputBox.Text, globalOutput), globalOutput);
        _settings.ModelBMaxOutputTokens = ZeroIfGlobal(ParseIntOr(ModelBOutputBox.Text, globalOutput), globalOutput);
        _settings.ModelCMaxOutputTokens = ZeroIfGlobal(ParseIntOr(ModelCOutputBox.Text, globalOutput), globalOutput);

        if (!string.IsNullOrWhiteSpace(TavilyKeyBox.Password))
        {
            _settings.SetTavilyApiKey(TavilyKeyBox.Password);
        }
        else if (_removeTavilyKey)
        {
            _settings.SetTavilyApiKey(string.Empty);
            _removeTavilyKey = false;
        }

        if (!string.IsNullOrWhiteSpace(BraveKeyBox.Password))
        {
            _settings.SetBraveApiKey(BraveKeyBox.Password);
        }
        else if (_removeBraveKey)
        {
            _settings.SetBraveApiKey(string.Empty);
            _removeBraveKey = false;
        }

        if (!string.IsNullOrWhiteSpace(OpenAlexKeyBox.Password))
        {
            _settings.SetOpenAlexApiKey(OpenAlexKeyBox.Password);
        }
        else if (_removeOpenAlexKey)
        {
            _settings.SetOpenAlexApiKey(string.Empty);
            _removeOpenAlexKey = false;
        }

        AiConnection? ollama = _settings.Connections.FirstOrDefault(c =>
            string.Equals(c.Id, AiConnection.OllamaId, StringComparison.OrdinalIgnoreCase));
        if (ollama is not null && !string.IsNullOrWhiteSpace(ollama.BaseAddress))
        {
            _settings.OllamaUrl = ollama.BaseAddress;
        }
    }

    private static EffortLevel SelectedEffort(ComboBox combo) =>
        combo.SelectedItem is EffortLevel effort ? effort : EffortLevel.ModelDefault;

    private static TemperatureChoice SelectedTemperature(ComboBox combo) =>
        combo.SelectedItem is TemperatureChoice choice ? choice : TemperatureChoice.Automatic;

    private static int ParseIntOr(string? text, int fallback) =>
        int.TryParse(text?.Trim(), out int value) ? value : fallback;

    private static int ZeroIfGlobal(int value, int global) =>
        value == global ? 0 : value;

    private static double ParseDoubleOr(string? text, double fallback) =>
        double.TryParse(text?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            ? value
            : fallback;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PersistFromUi();
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Settings");
        }
    }

    internal void PersistFromUi()
    {
        ApplyDraftToSettings();
        _settings.SpeechServerUrl = _myVoice.ServerAddress;
        foreach (AiConnection connection in _settings.Connections)
        {
            if (!AppSettings.TryValidateConnectionAddress(connection.BaseAddress, out string error, out bool httpWarning))
            {
                if (connection.IsBuiltIn && connection.Kind == AiConnectionKind.Guidance)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(connection.BaseAddress) &&
                    connection.Kind is AiConnectionKind.Guidance or AiConnectionKind.OpenAiCompatible)
                {
                    continue;
                }

                throw new InvalidOperationException(connection.Name + ": " + error);
            }

            if (httpWarning && !_settings.HttpAddressWarningAccepted)
            {
                MessageBoxResult confirm = MessageBox.Show(
                    this,
                    connection.Name + " uses http on a network address. Text and the key would travel unencrypted. Continue?",
                    "Settings",
                    MessageBoxButton.YesNo);
                if (confirm != MessageBoxResult.Yes)
                {
                    throw new InvalidOperationException("Save cancelled. Use https, or confirm the http warning.");
                }

                _settings.HttpAddressWarningAccepted = true;
            }
        }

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

        _settings.MaxInputCharacters = _settings.ClampMaxInputCharacters();
        _settings.MaxOutputTokens = _settings.ClampMaxOutputTokens();
        _settings.MaxOutputContinuations = _settings.ClampMaxOutputContinuations();
        _settings.Save();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private sealed class ConnectionRow(AiConnection connection, string status)
    {
        public AiConnection Connection { get; } = connection;

        public override string ToString() => Connection.Name + " — " + status;
    }
}
