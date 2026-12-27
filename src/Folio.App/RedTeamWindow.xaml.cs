using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;
using Folio.App.Theme;

namespace Folio.App;

public partial class RedTeamWindow : Window
{
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly Action<string> _openNotesTab;
    private RedTeamService? _session;
    private CancellationTokenSource? _cts;
    private bool _busy;

    private bool _attachLibrary;
    private string? _attachProjectId;
    private IReadOnlyList<string> _attachItemIds = Array.Empty<string>();
    private IReadOnlyList<string> _derivedFromItemIds = Array.Empty<string>();
    private FolioSkill? _skill;
    private bool _skillReady;
    private bool _uiReady;
    private bool _suppressPairEvents;

    public RedTeamWindow(string documentTitle, string documentMarkdown, Action<string> openNotesTab)
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        _uiReady = true;
        _documentTitle = documentTitle;
        _documentMarkdown = documentMarkdown;
        _openNotesTab = openNotesTab;

        SearchQueriesBox.Text = documentTitle;
        InitWebProviderCombo();
        InitModelPairCombos();
        RefreshHeader();
        ResolveSkillPreview();

        var settings = AppSettings.Load();
        if (!settings.CanRedTeam())
        {
            StatusText.Text = ModelPairUi.DualModelNeedKeysMessage("Red-team");
            StartButton.IsEnabled = false;
        }
        else
        {
            StatusText.Text = "Click Start opening round: A critiques the doc, then B pressure-tests A.";
            RefreshStartAvailability();
        }

        WebSearch_Changed(this, new RoutedEventArgs());
    }

    public void PrefillLibraryAttach(string projectId, IReadOnlyList<string>? itemIds = null)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return;
        }

        _attachLibrary = true;
        _attachProjectId = projectId.Trim();
        _attachItemIds = itemIds?.ToList() ?? new List<string>();
        UpdateContextStatus();
    }

    public void PrefillDerivedFrom(IReadOnlyList<string>? itemIds)
    {
        _derivedFromItemIds = itemIds is null
            ? Array.Empty<string>()
            : itemIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
    }

    private void InitModelPairCombos()
    {
        var settings = AppSettings.Load();
        _suppressPairEvents = true;
        ModelPairUi.FillPairCombos(PrimaryModelCombo, PartnerModelCombo, settings, settings.RedTeamPair());
        _suppressPairEvents = false;
        RefreshStartAvailability();
    }

    private ModelPair SelectedPair() =>
        ModelPairUi.SelectedPair(PrimaryModelCombo, PartnerModelCombo, AppSettings.Load());

    private void ModelPair_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _suppressPairEvents || _session is not null)
        {
            return;
        }

        RefreshHeader();
        RefreshStartAvailability();
    }

    private void RefreshStartAvailability()
    {
        if (_session is not null)
        {
            return;
        }

        var settings = AppSettings.Load();
        ModelPair pair = SelectedPair();
        StartButton.IsEnabled = !_busy && settings.CanUsePair(pair);
        if (!settings.CanUsePair(pair) && !_busy)
        {
            StatusText.Text = ModelPairUi.PairNeedKeysMessage(settings, pair);
        }
    }

    private void RefreshHeader()
    {
        var settings = AppSettings.Load();
        SessionHeader.Show(HeaderText, _documentTitle, ModelPairUi.HeaderLine(settings, SelectedPair()));
    }

    private void InitWebProviderCombo()
    {
        var settings = AppSettings.Load();
        WebProviderCombo.Items.Clear();
        if (settings.HasTavilyKey())
        {
            WebProviderCombo.Items.Add(WebSearchProviderKind.Tavily);
        }

        if (settings.HasBraveKey())
        {
            WebProviderCombo.Items.Add(WebSearchProviderKind.Brave);
        }

        // Articles = keyless scholarly indexes (DOAJ, OpenAlex, Crossref, PubMed, Europe PMC, arXiv).
        WebProviderCombo.Items.Add(WebSearchProviderKind.Articles);
        // Both = keyed providers first, then DuckDuckGo/Wikipedia, plus scholarly articles; always available.
        WebProviderCombo.Items.Add(WebSearchProviderKind.Both);

        if (WebProviderCombo.Items.Count > 0)
        {
            WebProviderCombo.SelectedIndex = WebProviderCombo.Items.Count - 1;
        }
    }

    private void WebSearch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        var settings = AppSettings.Load();
        bool want = WebSearchCheck.IsChecked == true;
        if (want && !settings.CanWebSearch())
        {
            WebSearchCheck.IsChecked = false;
            MessageBox.Show(
                this,
                "Add a Tavily and/or Brave API key under Edit → Settings… (or set TAVILY_API_KEY / BRAVE_API_KEY).",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            want = false;
        }

        WebProviderCombo.IsEnabled = want && WebProviderCombo.Items.Count > 0;
        SearchQueriesBox.IsEnabled = want;
        UpdateContextStatus();
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "Library attach can only be changed before a red-team round starts.",
                "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var settings = AppSettings.Load();
        var dialog = new LibraryAttachDialog(_documentMarkdown.Length, settings.ClampMaxInputCharacters())
        {
            Owner = this,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _attachLibrary = dialog.IncludeLibrary;
        _attachProjectId = dialog.SelectedProjectId;
        _attachItemIds = dialog.SelectedItemIds;
        UpdateContextStatus();
    }

    private void Assist_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        if (_session is null && !_skillReady)
        {
            ResolveSkillPreview();
        }

        UpdateContextStatus();
    }

    private void UpdateContextStatus()
    {
        if (!_uiReady || ContextStatusText is null)
        {
            return;
        }

        var parts = new List<string>();
        parts.Add("Moral");
        if (GuidanceCheck.IsChecked == true)
        {
            parts.Add("Guidance");
        }

        if (_skill is not null)
        {
            parts.Add(_skillReady ? $"Skill: {_skill.Title}" : "Skill: pending");
        }

        if (MemoryCheck.IsChecked == true)
        {
            parts.Add("Memory");
        }

        if (_attachLibrary && !string.IsNullOrWhiteSpace(_attachProjectId))
        {
            parts.Add(_attachItemIds.Count > 0
                ? $"Library: {_attachItemIds.Count} item(s)"
                : "Library: whole project");
        }

        if (WebSearchCheck.IsChecked == true)
        {
            parts.Add($"Web: {WebProviderCombo.SelectedItem}");
        }

        ContextStatusText.Text = string.Join(" · ", parts);
    }

    private IReadOnlyList<string> MemoryTerms()
    {
        if (MemoryCheck.IsChecked != true)
        {
            return Array.Empty<string>();
        }

        return FolioSkillRouter.CollectMemoryTerms(_documentTitle + "\n\n" + _documentMarkdown);
    }

    private void ResolveSkillPreview()
    {
        try
        {
            var service = new FolioSkillService(AppSettings.Load());
            var route = service.Preview(_documentTitle, _documentMarkdown, MemoryTerms());
            if (route.StrongMatch && route.MatchedSkill is not null)
            {
                _skill = FolioSkillGuard.Apply(route.MatchedSkill).Skill;
                _skillReady = true;
                SkillText.Text = $"Folio skill: {_skill.DisplayLabel}";
            }
            else
            {
                _skill = route.FallbackSkill;
                _skillReady = false;
                SkillText.Text = route.MixedSubjects
                    ? "Folio skill: mixed subject — generate or edit before Start"
                    : "Folio skill: no stored match — generate or edit before Start";
            }
        }
        catch (Exception ex)
        {
            SkillText.Text = "Folio skill: unavailable (" + ex.Message + ")";
        }
    }

    private void Skill_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "The Folio skill can only be changed before a red-team round starts.",
                "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var service = new FolioSkillService(AppSettings.Load());
        var dialog = new FolioSkillWindow(
            service,
            _documentTitle,
            _documentMarkdown,
            _skill,
            allowGenerate: true,
            extraTerms: MemoryTerms())
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true && dialog.ResultSkill is not null)
        {
            _skill = dialog.ResultSkill;
            _skillReady = true;
            SkillText.Text = $"Folio skill: {_skill.DisplayLabel}";
            StatusText.Text = "Folio skill saved. Start the opening round when ready.";
        }
    }

    private async Task<bool> EnsureSkillBeforeRoundAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        if (_skillReady && _skill is not null)
        {
            return true;
        }

        StatusText.Text = "No stored Folio skill fits. Model A is writing one for you to review…";
        var service = new FolioSkillService(settings);
        _skill = await service.EnsureSkillAsync(
            _documentTitle,
            _documentMarkdown,
            extraTerms: MemoryTerms(),
            cancellationToken: cancellationToken,
            writer: SelectedPair().Primary);
        _skillReady = true;
        SkillText.Text = $"Folio skill: {_skill.DisplayLabel}";
        StatusText.Text = "Review or edit the Folio skill, then Start opening round again.";
        MessageBox.Show(
            this,
            "A Folio skill was prepared for this subject. Review or edit it, then start the opening round. Model A and Model B wait for that start.",
            "Folio",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return false;
    }

    private readonly string _recoveryId = Guid.NewGuid().ToString("N");

    /// <summary>A round costs time and money, so its text survives a crash until this window closes.</summary>
    private void KeepForRecovery()
    {
        if (_session is not null)
        {
            RecoveryStore.Keep(_recoveryId, "Red-team: " + _documentTitle, null, _session.BuildNotesMarkdown());
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        RecoveryStore.Forget(_recoveryId);
        base.OnClosed(e);
    }

    private void AppendTurn(RedTeamTurn turn)
    {
        KeepForRecovery();
        var block = new Border
        {
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(10),
            Background = SpeakerPalette.Background(turn.Speaker),
            CornerRadius = new CornerRadius(4),
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = $"{turn.Label} · {turn.At:HH:mm:ss}",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6),
        });
        stack.Children.Add(new TextBox
        {
            Text = turn.Text,
            TextWrapping = TextWrapping.Wrap,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
        });
        block.Child = stack;
        TranscriptPanel.Children.Add(block);
        TranscriptScroll.ScrollToEnd();
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var settings = AppSettings.Load();
        ModelPair pair = SelectedPair();
        if (!settings.CanUsePair(pair))
        {
            MessageBox.Show(this, ModelPairUi.PairNeedKeysMessage(settings, pair), "Folio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        settings.RememberRedTeamPair(pair);
        try { settings.Save(); } catch { /* best effort */ }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();
        TranscriptPanel.Children.Clear();

        try
        {
            if (!await EnsureSkillBeforeRoundAsync(settings, _cts.Token))
            {
                return;
            }

            var packed = await RoundContextBuilder.BuildAsync(
                settings,
                _documentTitle,
                _documentMarkdown,
                _attachLibrary,
                _attachProjectId,
                _attachItemIds,
                MemoryCheck.IsChecked == true,
                GuidanceCheck.IsChecked == true,
                WebSearchCheck.IsChecked == true,
                SearchQueriesBox.Text,
                WebProviderCombo.SelectedItem is WebSearchProviderKind webProviderKind
                    ? webProviderKind
                    : WebSearchProviderKind.Both,
                _cts.Token,
                onStatus: status => StatusText.Text = status);
            _session = new RedTeamService(
                settings,
                _documentTitle,
                _documentMarkdown,
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                _skill,
                pair);

            StatusText.Text = packed.StatusSummary + " Model A critiquing…";
            AppendTurn(await _session.RunOpeningCritiqueAAsync(_cts.Token));

            StatusText.Text = "Model B responding…";
            AppendTurn(await _session.RunOpeningCritiqueBAsync(_cts.Token));

            StatusText.Text = "Opening round done. Ask follow-ups below.";
            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = true;
            SaveLibraryButton.IsEnabled = true;
            StartButton.Content = "Restart opening round";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            SetBusyUi(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void AskBoth_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: true);

    private async void AskA_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: false);

    private async void AskB_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: false, askB: true);

    private async Task AskAsync(bool askA, bool askB)
    {
        if (_busy || _session is null)
        {
            return;
        }

        string message = (UserInput.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(message))
        {
            StatusText.Text = "Type a question or instruction first.";
            return;
        }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();

        try
        {
            _session.AddUserTurn(message);
            AppendTurn(_session.Turns[^1]);
            UserInput.Clear();

            if (askA)
            {
                StatusText.Text = "Model A answering…";
                AppendTurn(await _session.AskModelAsync(RedTeamSpeaker.ModelA, message, _cts.Token));
            }

            if (askB)
            {
                StatusText.Text = "Model B answering…";
                AppendTurn(await _session.AskModelAsync(RedTeamSpeaker.ModelB, message, _cts.Token));
            }

            StatusText.Text = "Ready for another question.";
            NotesButton.IsEnabled = true;
            SaveLibraryButton.IsEnabled = true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            SetBusyUi(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _session.Turns.Count == 0)
        {
            return;
        }

        _openNotesTab(_session.BuildNotesMarkdown());
        DialogResult = true;
        Close();
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _session.Turns.Count == 0)
        {
            return;
        }

        var dialog = new SaveToLibraryDialog(
            $"Red-team: {_documentTitle}",
            _session.BuildNotesMarkdown(),
            LibraryItemKind.RedTeam,
            preferredProjectId: _attachProjectId,
            derivedFromItemIds: _derivedFromItemIds,
            createdBy: LibraryCreatedBy.RedTeam)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            StatusText.Text = $"Saved to library project \"{dialog.SavedProjectName}\".";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => TryCloseWindow();

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _cts is not null)
        {
            _cts.Cancel();
            StatusText.Text = "Stopping… The window stays open.";
        }
    }

    private void SetupToggle_Click(object sender, RoutedEventArgs e)
    {
        bool hide = SetupPanel.Visibility == Visibility.Visible;
        SetupPanel.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        SetupColumn.Width = hide ? new GridLength(0) : new GridLength(288);
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            TryCloseWindow();
        }
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_busy && !SessionRoundUi.ConfirmStopAndClose(this))
        {
            e.Cancel = true;
            return;
        }

        if (_busy)
        {
            _cts?.Cancel();
        }
    }

    private void TryCloseWindow()
    {
        if (_busy && !SessionRoundUi.ConfirmStopAndClose(this))
        {
            return;
        }

        if (_busy)
        {
            _cts?.Cancel();
        }

        Close();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 900)
        {
            SetupPanel.Visibility = Visibility.Collapsed;
            SetupColumn.Width = new GridLength(0);
        }
    }

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy && (_session is not null || AppSettings.Load().CanUsePair(SelectedPair()));
        PrimaryModelCombo.IsEnabled = !busy && _session is null;
        PartnerModelCombo.IsEnabled = !busy && _session is null;
        LibraryButton.IsEnabled = !busy && _session is null;
        SkillButton.IsEnabled = !busy && _session is null;
        GuidanceCheck.IsEnabled = !busy && _session is null;
        MemoryCheck.IsEnabled = !busy && _session is null;
        WebSearchCheck.IsEnabled = !busy && _session is null;
        WebProviderCombo.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        AskBothButton.IsEnabled = !busy && _session is not null;
        AskAButton.IsEnabled = !busy && _session is not null;
        AskBButton.IsEnabled = !busy && _session is not null;
        NotesButton.IsEnabled = !busy && _session is not null && _session.Turns.Count > 0;
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.Turns.Count > 0;
        UserInput.IsEnabled = !busy && _session is not null;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        FixedForSessionText.Visibility = _session is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_session is not null)
        {
            StartButton.Style = (Style)FindResource("FolioStandardButton");
        }

        Cursor = null;
    }
}
