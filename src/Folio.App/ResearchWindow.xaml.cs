using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App;

public partial class ResearchWindow : Window
{
    private string _documentTitle;
    private string _documentMarkdown;
    private readonly Action<string> _openNotesTab;
    private ResearchService? _session;
    private CancellationTokenSource? _cts;
    private bool _busy;

    private bool _attachLibrary;
    private string? _attachProjectId;
    private IReadOnlyList<string> _attachItemIds = Array.Empty<string>();
    private IReadOnlyList<string> _derivedFromItemIds = Array.Empty<string>();
    private FolioSkill? _skill;
    private bool _skillReady;
    private readonly ResearchMode _mode;
    private readonly List<string> _sourceItemIds = new();
    private bool _uiReady;
    private bool _suppressPairEvents;

    public ResearchWindow(string documentTitle, string documentMarkdown, Action<string> openNotesTab)
        : this(documentTitle, documentMarkdown, openNotesTab, ResearchMode.Research)
    {
    }

    public ResearchWindow(
        string documentTitle,
        string documentMarkdown,
        Action<string> openNotesTab,
        ResearchMode mode)
    {
        InitializeComponent();
        _uiReady = true;
        _documentTitle = documentTitle;
        _documentMarkdown = documentMarkdown;
        _openNotesTab = openNotesTab;
        _mode = mode;

        Title = ResearchModeInfo.WindowTitle(_mode);
        StartButton.Content = ResearchModeInfo.StartButtonLabel(_mode);
        ConstraintPanel.Visibility = ResearchModeInfo.ShowsConstraintBrief(_mode)
            ? Visibility.Visible
            : Visibility.Collapsed;
        AttachedNotesPanel.Visibility = ResearchModeInfo.ShowsAttachedNotes(_mode)
            ? Visibility.Visible
            : Visibility.Collapsed;

        SearchQueriesBox.Text = documentTitle;
        InitWebProviderCombo();
        InitModelPairCombos();
        RefreshHeader();
        ResolveSkillPreview();

        var settings = AppSettings.Load();
        if (!settings.CanRedTeam())
        {
            StatusText.Text = ModelPairUi.DualModelNeedKeysMessage(ResearchModeInfo.DisplayName(_mode));
            StartButton.IsEnabled = false;
        }
        else
        {
            StatusText.Text = OpeningStatusText();
            RefreshStartAvailability();
        }

        WebSearch_Changed(this, new RoutedEventArgs());
    }

    public void PrefillAttachedNotes(string? notes, IReadOnlyList<string>? sourceItemIds = null)
    {
        if (!string.IsNullOrWhiteSpace(notes))
        {
            AttachedNotesBox.Text = notes.Trim();
        }

        if (sourceItemIds is not null)
        {
            foreach (string id in sourceItemIds.Where(id => !string.IsNullOrWhiteSpace(id)))
            {
                if (!_sourceItemIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    _sourceItemIds.Add(id);
                }
            }
        }
    }

    private string OpeningStatusText() => _mode switch
    {
        ResearchMode.GapMap =>
            "Optional constraint brief, then Start: A maps known facts, weak claims, missing evidence, and gaps; B checks overclaim.",
        ResearchMode.PriorArt =>
            "Start prior art: A lists earlier approaches from sources that were actually provided; B checks provenance.",
        ResearchMode.ContradictionHunt =>
            "Start contradiction hunt: A lists claims that cannot all be true; B checks whether each conflict is real.",
        ResearchMode.Transfer =>
            "Start transfer: A proposes ideas from nearby projects; B attacks weak transfers. Neighbours are nearby, not proven.",
        ResearchMode.HypothesisSheet =>
            "Start hypothesis sheet: A writes 3–5 labelled hypotheses; B attacks the weakest. You keep, kill, or rewrite after the round.",
        ResearchMode.Synthesis =>
            "Optional brief and attached notes, then Start: A writes a draft proposal; B fact-checks. Nothing is saved until you Save.",
        _ => "Start research round: A researches the subject (facts, Q&A); B verifies and extends.",
    };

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

        // Both = keyed providers first, then DuckDuckGo/Wikipedia; always available.
        WebProviderCombo.Items.Add(WebSearchProviderKind.Both);

        if (WebProviderCombo.Items.Count > 0)
        {
            WebProviderCombo.SelectedIndex = WebProviderCombo.Items.Count - 1;
        }
    }

    private void InitModelPairCombos()
    {
        var settings = AppSettings.Load();
        _suppressPairEvents = true;
        ModelPairUi.FillPairCombos(PrimaryModelCombo, PartnerModelCombo, settings, settings.ResearchPair());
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
        else if (!_busy && _session is null && string.IsNullOrWhiteSpace(StatusText.Text) == false)
        {
            // Keep existing opening guidance unless the pair itself is blocked.
        }
    }

    private void RefreshHeader()
    {
        var settings = AppSettings.Load();
        HeaderText.Text =
            $"Document: {_documentTitle}\n" +
            ModelPairUi.HeaderLine(settings, SelectedPair());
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
            MessageBox.Show(this, "Library attach can only be changed before a research round starts.",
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

    private void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_session is not null)
        {
            MessageBox.Show(
                this,
                "A research round is already in progress. Close and open Research again on a tab that includes the URL, or use File → Import → Import from URL… then Research that tab.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new ImportUrlDialog
        {
            Owner = this,
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ResultMarkdown))
        {
            return;
        }

        string imported = dialog.ResultMarkdown!;
        if (string.IsNullOrWhiteSpace(_documentMarkdown))
        {
            _documentMarkdown = imported;
        }
        else
        {
            _documentMarkdown = _documentMarkdown.TrimEnd() + "\n\n---\n\n" + imported.TrimStart();
        }

        if (!string.IsNullOrWhiteSpace(dialog.ResultDisplayName))
        {
            _documentTitle = $"{_documentTitle} + URL";
        }

        RefreshHeader();
        ResolveSkillPreview();
        StatusText.Text = "URL content added to the research document. Start research when ready.";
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
            MessageBox.Show(this, "The Folio skill can only be changed before a research round starts.",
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
            StatusText.Text = "Folio skill saved. Start the research round when ready.";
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
        StatusText.Text = "Review or edit the Folio skill, then Start research round again.";
        MessageBox.Show(
            this,
            "A Folio skill was prepared for this subject. Review or edit it, then start the research round. Model A and Model B wait for that start.",
            "Folio",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return false;
    }

    private void AppendTurn(RedTeamTurn turn)
    {
        var block = new Border
        {
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(10),
            Background = turn.Speaker switch
            {
                RedTeamSpeaker.User => new SolidColorBrush(Color.FromRgb(0xEE, 0xF5, 0xFF)),
                RedTeamSpeaker.ModelA => new SolidColorBrush(Color.FromRgb(0xFF, 0xF8, 0xE7)),
                _ => new SolidColorBrush(Color.FromRgb(0xE8, 0xF4, 0xFC)),
            },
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

        settings.RememberResearchPair(pair);
        try { settings.Save(); } catch { /* best effort */ }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();
        TranscriptPanel.Children.Clear();

        try
        {
            string brief = (ConstraintBriefBox.Text ?? string.Empty).Trim();
            string attached = (AttachedNotesBox.Text ?? string.Empty).Trim();
            string? refuse = ResearchService.RefuseIfCannotStart(_mode, _documentMarkdown, brief);
            if (refuse is not null)
            {
                StatusText.Text = refuse;
                MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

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
            bool memoryEmpty = MemoryCheck.IsChecked != true || string.IsNullOrWhiteSpace(packed.MemoryMarkdown);
            _session = new ResearchService(
                settings,
                _documentTitle,
                _documentMarkdown,
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                _skill,
                _mode,
                brief,
                attached,
                memoryEmpty,
                CombinedSourceIds(),
                pair: pair);

            StatusText.Text = packed.StatusSummary + " Model A researching…";
            AppendTurn(await _session.RunPrimaryResearchAsync(_cts.Token));

            StatusText.Text = "Model B verifying…";
            AppendTurn(await _session.RunVerificationPassAsync(_cts.Token));

            StatusText.Text = $"{ResearchModeInfo.DisplayName(_mode)} round done. Ask follow-ups below.";
            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = _session.OpeningRoundComplete;
            SaveLibraryButton.IsEnabled = _session.OpeningRoundComplete;
            StartButton.Content = "Restart " + ResearchModeInfo.DisplayName(_mode).ToLowerInvariant() + " round";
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
            StatusText.Text = ResearchModeInfo.EmptyFollowUpRefusal;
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

    private void AttachNotes_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "Attached notes can only be changed before a round starts.",
                "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var settings = AppSettings.Load();
        var dialog = new LibraryAttachDialog(_documentMarkdown.Length, settings.ClampMaxInputCharacters())
        {
            Owner = this,
        };

        if (dialog.ShowDialog() != true || !dialog.IncludeLibrary || string.IsNullOrWhiteSpace(dialog.SelectedProjectId))
        {
            return;
        }

        var store = LibraryStore.FromSettings(settings);
        var project = store.GetProject(dialog.SelectedProjectId);
        if (project is null)
        {
            return;
        }

        IReadOnlyList<string> ids = dialog.SelectedItemIds.Count > 0
            ? dialog.SelectedItemIds
            : project.FocusItemIds.Count > 0
                ? project.FocusItemIds
                : project.Items.Select(i => i.Id).Take(4).ToList();

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(AttachedNotesBox.Text))
        {
            sb.AppendLine(AttachedNotesBox.Text.Trim());
            sb.AppendLine();
        }

        foreach (string id in ids)
        {
            var item = project.Items.FirstOrDefault(i =>
                string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                continue;
            }

            string body;
            try
            {
                body = store.ReadItemMarkdown(project.Id, item.Id);
            }
            catch
            {
                continue;
            }

            sb.AppendLine($"## {item.Title} (`{item.Id}`)");
            sb.AppendLine();
            sb.AppendLine(body.Trim());
            sb.AppendLine();
            if (!_sourceItemIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
            {
                _sourceItemIds.Add(item.Id);
            }
        }

        AttachedNotesBox.Text = sb.ToString().Trim();
        StatusText.Text = "Notes attached. Start the synthesis round when ready.";
    }

    private IReadOnlyList<string> CombinedSourceIds()
    {
        return _derivedFromItemIds
            .Concat(_attachItemIds)
            .Concat(_sourceItemIds)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.OpeningRoundComplete)
        {
            StatusText.Text = "Model B's pass is required before notes can be opened.";
            return;
        }

        _openNotesTab(_session.BuildNotesMarkdown());
        DialogResult = true;
        Close();
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.OpeningRoundComplete)
        {
            StatusText.Text = "Model B's pass is required before notes can be saved.";
            return;
        }

        var dialog = new SaveToLibraryDialog(
            $"{ResearchModeInfo.DisplayName(_mode)}: {_documentTitle}",
            _session.BuildNotesMarkdown(),
            LibraryItemKind.Research,
            preferredProjectId: _attachProjectId,
            derivedFromItemIds: CombinedSourceIds(),
            createdBy: LibraryCreatedBy.Research)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            StatusText.Text = $"Saved to library project \"{dialog.SavedProjectName}\".";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _cts is not null)
        {
            _cts.Cancel();
            StatusText.Text = "Cancelling…";
            return;
        }

        Close();
    }

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy && (_session is not null || AppSettings.Load().CanUsePair(SelectedPair()));
        PrimaryModelCombo.IsEnabled = !busy && _session is null;
        PartnerModelCombo.IsEnabled = !busy && _session is null;
        LibraryButton.IsEnabled = !busy && _session is null;
        AddUrlButton.IsEnabled = !busy && _session is null;
        SkillButton.IsEnabled = !busy && _session is null;
        GuidanceCheck.IsEnabled = !busy && _session is null;
        MemoryCheck.IsEnabled = !busy && _session is null;
        WebSearchCheck.IsEnabled = !busy && _session is null;
        WebProviderCombo.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        AskBothButton.IsEnabled = !busy && _session is not null;
        AskAButton.IsEnabled = !busy && _session is not null;
        AskBButton.IsEnabled = !busy && _session is not null;
        NotesButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        UserInput.IsEnabled = !busy && _session is not null;
        ConstraintBriefBox.IsEnabled = !busy && _session is null;
        AttachedNotesBox.IsEnabled = !busy && _session is null;
        AttachNotesButton.IsEnabled = !busy && _session is null;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }
}
