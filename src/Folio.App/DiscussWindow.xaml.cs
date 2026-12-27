using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;
using Folio.App.Theme;

namespace Folio.App;

public partial class DiscussWindow : Window
{
    private readonly Func<DiscussHostState> _getHostState;
    private readonly Action<string> _openNotesTab;
    private readonly Action<string, string?> _openMarkdownTab;
    private readonly Action<string> _insertIntoCurrentTab;
    private DiscussService? _session;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _uiReady;
    private bool _suppressSourceChange;

    private bool _attachLibrary;
    private string? _attachProjectId;
    private IReadOnlyList<string> _attachItemIds = Array.Empty<string>();
    private FolioSkill? _skill;
    private DiscussLibraryPin? _libraryPin;
    private PickedDocument? _filePin;
    private LibraryItemRef? _savedNotes;
    private string? _pinnedTabKey;
    private string _documentTitle = "Untitled";
    private string _documentMarkdown = string.Empty;
    private string? _lastAgentReply;

    /// <summary>Opens a library item in a tab that saves back to that item.</summary>
    public Action<string, string, LibraryItemRef>? OpenLibraryItem { get; init; }

    /// <summary>Opens Blog post with this input.</summary>
    public Action<ArticleInput, Window, LibraryItemRef?>? WriteArticle { get; init; }

    public DiscussWindow(
        Func<DiscussHostState> getHostState,
        Action<string> openNotesTab,
        Action<string, string?> openMarkdownTab,
        Action<string> insertIntoCurrentTab,
        DiscussLibraryPin? libraryPin = null)
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        ApplyAskLayout(Width);
        _uiReady = true;
        _getHostState = getHostState ?? throw new ArgumentNullException(nameof(getHostState));
        _openNotesTab = openNotesTab ?? throw new ArgumentNullException(nameof(openNotesTab));
        _openMarkdownTab = openMarkdownTab ?? throw new ArgumentNullException(nameof(openMarkdownTab));
        _insertIntoCurrentTab = insertIntoCurrentTab ?? throw new ArgumentNullException(nameof(insertIntoCurrentTab));
        _libraryPin = libraryPin;

        InitAgentCombo();
        InitWebProviderCombo();
        ReloadSources(selectLibraryPin: libraryPin is not null);
        ResolveCurrentDocument();
        SearchQueriesBox.Text = _documentTitle;
        RefreshHeader();
        ResolveSkillPreview();

        var settings = AppSettings.Load();
        AskCButton.Visibility = settings.ModelCEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!settings.CanUseAnyModel())
        {
            StatusText.Text =
                "Discussion needs a ready Model A, Model B, or Model C. Configure a connection under Edit → Settings…";
            SetAskEnabled(false);
        }
        else
        {
            StatusText.Text =
                "Type a question about this document or a quoted passage. The document stays editable. Models wait for Send.";
        }

        WebSearch_Changed(this, new RoutedEventArgs());
        OpenTabButton.IsEnabled = _libraryPin is not null;
    }

    public void PinLibraryItem(DiscussLibraryPin pin)
    {
        _libraryPin = pin ?? throw new ArgumentNullException(nameof(pin));
        _filePin = null;
        _pinnedTabKey = null;
        ShowPinnedDocument();
        Activate();
    }

    private void PinFile(PickedDocument file)
    {
        _filePin = file;
        _libraryPin = null;
        _pinnedTabKey = null;
        ShowPinnedDocument();
    }

    private void ShowPinnedDocument()
    {
        ReloadSources(selectLibraryPin: true);
        ResolveCurrentDocument();
        SearchQueriesBox.Text = _documentTitle;
        RefreshHeader();
        ResolveSkillPreview();
        OpenTabButton.IsEnabled = true;
        StatusText.Text = $"\"{_documentTitle}\" is loaded. Ask a question, or open it as a tab to edit it.";
    }

    /// <summary>Picks up edits and tab changes made while this window was in the background.</summary>
    private void Window_Activated(object? sender, EventArgs e)
    {
        if (!_uiReady || _busy)
        {
            return;
        }

        string title = _documentTitle;
        ResolveCurrentDocument();
        if (title != _documentTitle)
        {
            SearchQueriesBox.Text = _documentTitle;
            RefreshHeader();
            ResolveSkillPreview();
        }
    }

    public void FocusCurrentTab()
    {
        _libraryPin = null;
        _filePin = null;
        _pinnedTabKey = null;
        ReloadSources(selectLibraryPin: false);
        ResolveCurrentDocument();
        RefreshHeader();
        ResolveSkillPreview();
        OpenTabButton.IsEnabled = false;
        Activate();
    }

    private void InitAgentCombo()
    {
        var settings = AppSettings.Load();
        AgentCombo.Items.Clear();
        AgentCombo.Items.Add("Ask Model A");
        AgentCombo.Items.Add("Ask Model B");
        if (settings.ModelCEnabled)
        {
            AgentCombo.Items.Add("Ask Model C");
        }

        AgentCombo.Items.Add("Ask both");
        AgentCombo.SelectedIndex = 0;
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

    private void ReloadSources(bool selectLibraryPin)
    {
        _suppressSourceChange = true;
        try
        {
            SourceCombo.Items.Clear();
            SourceCombo.Items.Add(new SourceChoice("Current tab (live)", SourceKind.CurrentTab));

            DiscussHostState host = _getHostState();
            foreach (DiscussTabSnapshot tab in host.OpenTabs)
            {
                SourceCombo.Items.Add(new SourceChoice($"Open tab: {tab.Title}", SourceKind.OpenTab, tab.Key));
            }

            if (_libraryPin is not null)
            {
                SourceCombo.Items.Add(new SourceChoice(
                    $"Library: {_libraryPin.Title}",
                    SourceKind.LibraryItem,
                    ProjectId: _libraryPin.ProjectId,
                    ItemId: _libraryPin.ItemId));
            }

            if (_filePin is not null)
            {
                SourceCombo.Items.Add(new SourceChoice($"File: {_filePin.Title}", SourceKind.File));
            }

            if (selectLibraryPin && (_libraryPin is not null || _filePin is not null))
            {
                SourceCombo.SelectedIndex = SourceCombo.Items.Count - 1;
            }
            else if (!string.IsNullOrWhiteSpace(_pinnedTabKey))
            {
                int index = 0;
                for (int i = 0; i < SourceCombo.Items.Count; i++)
                {
                    if (SourceCombo.Items[i] is SourceChoice choice &&
                        choice.Kind == SourceKind.OpenTab &&
                        string.Equals(choice.TabKey, _pinnedTabKey, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                SourceCombo.SelectedIndex = index;
            }
            else
            {
                SourceCombo.SelectedIndex = 0;
            }
        }
        finally
        {
            _suppressSourceChange = false;
        }
    }

    private void SourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _suppressSourceChange)
        {
            return;
        }

        if (SourceCombo.SelectedItem is SourceChoice choice)
        {
            _pinnedTabKey = choice.Kind == SourceKind.OpenTab ? choice.TabKey : null;
        }

        ResolveCurrentDocument();
        RefreshHeader();
        ResolveSkillPreview();
        SearchQueriesBox.Text = _documentTitle;
        OpenTabButton.IsEnabled = SourceCombo.SelectedItem is SourceChoice { Kind: SourceKind.LibraryItem or SourceKind.File };
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryPin is not null)
        {
            try
            {
                _libraryPin = _libraryPin with
                {
                    Markdown = LibraryStore.FromSettings().ReadItemMarkdown(_libraryPin.ProjectId, _libraryPin.ItemId),
                };
            }
            catch (Exception ex)
            {
                CrashLog.Write("DiscussWindow.Refresh", ex);
                StatusText.Text = "The library item could not be read again. The earlier text is still loaded. " + ex.Message;
                return;
            }
        }

        ReloadSources(selectLibraryPin: SourceCombo.SelectedItem is SourceChoice { Kind: SourceKind.LibraryItem or SourceKind.File });
        ResolveCurrentDocument();
        RefreshHeader();
        ResolveSkillPreview();
        StatusText.Text = "Source refreshed. Later answers will use the current document text.";
    }

    private void ResolveCurrentDocument()
    {
        ReadCurrentDocument();
        if (DocumentBox.Text != _documentMarkdown)
        {
            DocumentBox.Text = _documentMarkdown;
            DocumentBox.ScrollToHome();
        }

        bool empty = string.IsNullOrWhiteSpace(_documentMarkdown);
        DocumentInfoText.Text = empty
            ? "No document. Open a tab with text, or use Choose document…"
            : $"{_documentTitle}  ·  {_documentMarkdown.Length:N0} characters";
        ArticleButton.IsEnabled = !_busy && !empty && WriteArticle is not null;
    }

    private void ReadCurrentDocument()
    {
        DiscussHostState host = _getHostState();
        SourceChoice? choice = SourceCombo.SelectedItem as SourceChoice;

        if (choice?.Kind == SourceKind.File && _filePin is not null)
        {
            _documentTitle = _filePin.Title;
            _documentMarkdown = _filePin.Markdown;
            return;
        }

        if (choice?.Kind == SourceKind.LibraryItem && _libraryPin is not null)
        {
            _documentTitle = _libraryPin.Title;
            _documentMarkdown = _libraryPin.Markdown;
            return;
        }

        if (choice?.Kind == SourceKind.OpenTab && !string.IsNullOrWhiteSpace(choice.TabKey))
        {
            DiscussTabSnapshot? tab = host.OpenTabs.FirstOrDefault(t =>
                string.Equals(t.Key, choice.TabKey, StringComparison.Ordinal));
            if (tab is not null)
            {
                _documentTitle = tab.Title;
                _documentMarkdown = tab.Markdown;
                return;
            }
        }

        if (host.CurrentTab is not null)
        {
            _documentTitle = host.CurrentTab.Title;
            _documentMarkdown = host.CurrentTab.Markdown;
            return;
        }

        _documentTitle = "Untitled";
        _documentMarkdown = string.Empty;
    }

    /// <summary>The library item under discussion, also when it is open as a tab.</summary>
    private LibraryItemRef? CurrentLibraryItem()
    {
        SourceChoice? choice = SourceCombo.SelectedItem as SourceChoice;
        return choice?.Kind switch
        {
            SourceKind.File => null,
            SourceKind.LibraryItem when _libraryPin is not null => new LibraryItemRef(_libraryPin.ProjectId, _libraryPin.ItemId),
            SourceKind.OpenTab => _getHostState().OpenTabs.FirstOrDefault(t => t.Key == choice.TabKey)?.Library,
            _ => _getHostState().CurrentTab?.Library,
        };
    }

    private string CurrentSelection()
    {
        if (!string.IsNullOrWhiteSpace(DocumentBox.SelectedText))
        {
            return DocumentBox.SelectedText;
        }

        DiscussHostState host = _getHostState();
        SourceChoice? choice = SourceCombo.SelectedItem as SourceChoice;
        if (choice?.Kind == SourceKind.OpenTab && !string.IsNullOrWhiteSpace(choice.TabKey))
        {
            return host.OpenTabs.FirstOrDefault(t =>
                string.Equals(t.Key, choice.TabKey, StringComparison.Ordinal))?.SelectedText ?? string.Empty;
        }

        return host.CurrentTab?.SelectedText ?? string.Empty;
    }

    private void RefreshHeader()
    {
        var settings = AppSettings.Load();
        SessionHeader.Show(
            HeaderText,
            _documentTitle,
            $"Model A: {settings.ModelADisplay} · Model B: {settings.ModelBDisplay}" +
            (settings.ModelCEnabled ? $" · Model C: {settings.ModelCDisplay}" : string.Empty));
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

        WebProviderCombo.IsEnabled = want && WebProviderCombo.Items.Count > 0 && !_busy;
        SearchQueriesBox.IsEnabled = want && !_busy;
        UpdateContextStatus();
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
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

    private void LibraryItem_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new DocumentPickDialog(
            "What do you want to discuss?",
            "Choose an open tab, a library item, or a file on disk.",
            several: false,
            _getHostState().OpenTabs)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true || dialog.Picked.Count == 0)
        {
            return;
        }

        PickedDocument picked = dialog.Picked[0];
        if (picked.TabKey is not null)
        {
            // An open tab stays live: later answers see the edits made there.
            _libraryPin = null;
            _filePin = null;
            _pinnedTabKey = picked.TabKey;
            ReloadSources(selectLibraryPin: false);
            ResolveCurrentDocument();
            SearchQueriesBox.Text = _documentTitle;
            RefreshHeader();
            ResolveSkillPreview();
            OpenTabButton.IsEnabled = false;
            StatusText.Text = $"\"{_documentTitle}\" is loaded. Later answers follow your edits in that tab.";
        }
        else if (picked.Library is { } item)
        {
            PinLibraryItem(new DiscussLibraryPin(item.ProjectId, item.ItemId, picked.Title, picked.Markdown));
        }
        else
        {
            PinFile(picked);
        }
    }

    private void OpenTab_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryPin is { } pin && OpenLibraryItem is not null)
        {
            OpenLibraryItem(pin.Markdown, pin.Title, new LibraryItemRef(pin.ProjectId, pin.ItemId));
        }
        else if (_libraryPin is not null || _filePin is not null)
        {
            _openMarkdownTab(_documentMarkdown, _documentTitle);
        }
        else
        {
            return;
        }

        FocusCurrentTab();
        StatusText.Text = "Opened as a tab. This discussion follows your edits there.";
    }

    private void Assist_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        UpdateContextStatus();
    }

    private void UpdateContextStatus()
    {
        if (!_uiReady || ContextStatusText is null)
        {
            return;
        }

        var parts = new List<string> { "Moral" };
        if (GuidanceCheck.IsChecked == true)
        {
            parts.Add("Guidance");
        }

        if (_skill is not null)
        {
            parts.Add($"Skill: {_skill.Title}");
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

        if (!string.IsNullOrWhiteSpace(QuoteBox.Text))
        {
            parts.Add("Quoted passage");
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
                SkillText.Text = $"Folio skill: {_skill.DisplayLabel}";
            }
            else
            {
                _skill = FolioSkillGuard.Apply(route.FallbackSkill).Skill;
                SkillText.Text = route.MixedSubjects
                    ? $"Folio skill: {_skill.DisplayLabel} (mixed subject — you can edit)"
                    : $"Folio skill: {_skill.DisplayLabel} (fallback — you can edit)";
            }
        }
        catch (Exception ex)
        {
            SkillText.Text = "Folio skill: unavailable (" + ex.Message + ")";
        }

        UpdateContextStatus();
    }

    private void Skill_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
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
            SkillText.Text = $"Folio skill: {_skill.DisplayLabel}";
            StatusText.Text = "Folio skill saved. Ask a question when ready.";
            UpdateContextStatus();
        }
    }

    private void Quote_Click(object sender, RoutedEventArgs e)
    {
        string selected = CurrentSelection().Trim();
        if (string.IsNullOrWhiteSpace(selected))
        {
            StatusText.Text = "Select a passage in the document first, then Quote selection.";
            return;
        }

        QuoteBox.Text = selected;
        UpdateContextStatus();
        StatusText.Text = "Quoted passage attached. Ask about that part of the document.";
    }

    private void ScienceCheck_Click(object sender, RoutedEventArgs e)
    {
        if (BuildScienceRequest() is { } request)
        {
            new ScienceCheckWindow(request) { Owner = this }.ShowDialog();
        }
    }

    /// <summary>The quote if there is one, otherwise the editor selection.</summary>
    internal ScienceCheckRequest? BuildScienceRequest()
    {
        bool quoted = !string.IsNullOrWhiteSpace(QuoteBox.Text);
        string text = quoted ? QuoteBox.Text : CurrentSelection();
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Select a passage in the editor or quote one first, then Check science.";
            return null;
        }

        return new ScienceCheckRequest(_documentTitle, quoted ? "Quoted passage" : "Selection", text)
        {
            OpenNotes = markdown => _openMarkdownTab(markdown, "Science check"),
        };
    }

    private void ClearQuote_Click(object sender, RoutedEventArgs e)
    {
        QuoteBox.Clear();
        UpdateContextStatus();
    }

    private readonly string _recoveryId = Guid.NewGuid().ToString("N");

    /// <summary>A round costs time and money, so its text survives a crash until this window closes.</summary>
    private void KeepForRecovery()
    {
        if (_session is not null)
        {
            RecoveryStore.Keep(_recoveryId, "Discussion: " + _documentTitle, null, _session.BuildNotesMarkdown());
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
        EmptyTranscriptText.Visibility = Visibility.Collapsed;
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

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        string selected = AgentCombo.SelectedItem as string ?? "Ask Model A";
        await AskAsync(
            askA: selected is "Ask Model A" or "Ask both",
            askB: selected is "Ask Model B" or "Ask both",
            askC: selected is "Ask Model C");
    }

    private async void AskA_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: false, askC: false);

    private async void AskB_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: false, askB: true, askC: false);

    private async void AskC_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: false, askB: false, askC: true);

    private async void AskBoth_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: true, askC: false);

    private async Task AskAsync(bool askA, bool askB, bool askC)
    {
        if (_busy)
        {
            return;
        }

        string message = (UserInput.Text ?? string.Empty).Trim();
        if (DiscussService.IsQuestionEmpty(message))
        {
            StatusText.Text = ResearchModeInfo.EmptyFollowUpRefusal;
            return;
        }

        var settings = AppSettings.Load();
        if (askA && !settings.CanUseModelA())
        {
            StatusText.Text = settings.DescribeSlotBlocker(ModelSlot.A);
            return;
        }

        if (askB && !settings.CanUseModelB())
        {
            StatusText.Text = settings.DescribeSlotBlocker(ModelSlot.B);
            return;
        }

        if (askC && !settings.CanUseModelC())
        {
            StatusText.Text = settings.ModelCEnabled
                ? settings.DescribeSlotBlocker(ModelSlot.C)
                : "Enable Model C under Edit → Settings…";
            return;
        }

        ResolveCurrentDocument();
        string? refuse = DiscussService.RefuseIfCannotDiscuss(_documentMarkdown);
        if (refuse is not null)
        {
            StatusText.Text = refuse;
            MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string document = LocalOnlyText.ForPrompt(CurrentLibraryItem(), _documentMarkdown);
        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();

        try
        {
            var packed = await RoundContextBuilder.BuildAsync(
                settings,
                _documentTitle,
                document,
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
            _session ??= new DiscussService(
                settings,
                _documentTitle,
                document,
                QuoteBox.Text,
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                _skill);

            _session.UpdateDocument(_documentTitle, document, QuoteBox.Text);
            _session.UpdateAssistContext(
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                _skill);

            _session.AddUserTurn(message);
            AppendTurn(_session.Turns[^1]);
            UserInput.Clear();

            if (askA)
            {
                StatusText.Text = "Model A answering…";
                var turn = await _session.AskModelAsync(RedTeamSpeaker.ModelA, message, _cts.Token);
                AppendTurn(turn);
                _lastAgentReply = turn.Text;
            }

            if (askB)
            {
                StatusText.Text = "Model B answering…";
                var turn = await _session.AskModelAsync(RedTeamSpeaker.ModelB, message, _cts.Token);
                AppendTurn(turn);
                _lastAgentReply = turn.Text;
            }

            if (askC)
            {
                StatusText.Text = "Model C answering…";
                var turn = await _session.AskModelAsync(RedTeamSpeaker.ModelC, message, _cts.Token);
                AppendTurn(turn);
                _lastAgentReply = turn.Text;
            }

            StatusText.Text = packed.StatusSummary + " Ready for another question.";
            NotesButton.IsEnabled = _session.Turns.Count > 0;
            SaveLibraryButton.IsEnabled = _session.Turns.Count > 0;
            InsertButton.IsEnabled = !string.IsNullOrWhiteSpace(_lastAgentReply);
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

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastAgentReply))
        {
            StatusText.Text = "Ask an agent first, then insert the reply.";
            return;
        }

        _insertIntoCurrentTab(_lastAgentReply);
        StatusText.Text = "Inserted the last reply into the current editor tab.";
    }

    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _session.Turns.Count == 0)
        {
            StatusText.Text = "Ask a question before opening discussion notes.";
            return;
        }

        _openNotesTab(_session.BuildNotesMarkdown());
    }

    private void Article_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || WriteArticle is null)
        {
            return;
        }

        ResolveCurrentDocument();
        LibraryItemRef? item = CurrentLibraryItem();
        var ids = new[] { item?.ItemId, _savedNotes?.ItemId }.OfType<string>().ToList();
        SessionSource[] sources = _session is { Turns.Count: > 0 }
            ? [new SessionSource($"Discussion: {_documentTitle}", SessionSourceKind.Text, _session.BuildNotesMarkdown())]
            : [];
        WriteArticle(new ArticleInput(_documentTitle, _documentMarkdown, sources, [], ids), this, item);
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _session.Turns.Count == 0)
        {
            StatusText.Text = "Ask a question before saving discussion notes.";
            return;
        }

        LibraryItemRef? document = CurrentLibraryItem();
        if (_savedNotes is { } saved && LibraryItemSaver.Resolve(LibraryStore.FromSettings(), saved) is { } known)
        {
            // The same discussion went on. One item per discussion, not one per click.
            try
            {
                LibraryItemSaver.Save(LibraryStore.FromSettings(), known, _session.BuildNotesMarkdown());
                StatusText.Text = "The saved discussion is up to date.";
            }
            catch (Exception ex)
            {
                CrashLog.Write("DiscussWindow.SaveLibrary", ex);
                StatusText.Text = ex.Message;
            }

            return;
        }

        var dialog = new SaveToLibraryDialog(
            $"Discussion: {_documentTitle}",
            _session.BuildNotesMarkdown(),
            LibraryItemKind.Discuss,
            preferredProjectId: document?.ProjectId ?? _attachProjectId,
            derivedFromItemIds: document is null ? null : new[] { document.ItemId },
            createdBy: LibraryCreatedBy.Discuss)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            StatusText.Text = $"Saved to library project \"{dialog.SavedProjectName}\".";
            _savedNotes = dialog.SavedItem is null || dialog.SavedProjectId is null
                ? null
                : new LibraryItemRef(dialog.SavedProjectId, dialog.SavedItem.Id);
        }
    }

    private void UserInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            e.Handled = true;
            Send_Click(sender, e);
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

    private void AskMenu_Click(object sender, RoutedEventArgs e)
    {
        if (AskMenuButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = AskMenuButton;
            menu.IsOpen = true;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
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
        ApplyAskLayout(e.NewSize.Width);
        if (e.NewSize.Width < 900)
        {
            SetupPanel.Visibility = Visibility.Collapsed;
            SetupColumn.Width = new GridLength(0);
        }
    }

    private void ApplyAskLayout(double width)
    {
        bool compact = width < 1000;
        AskAButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        AskBButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        AskBothButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        AskMenuButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        var settings = AppSettings.Load();
        AskCButton.Visibility = !compact && settings.ModelCEnabled ? Visibility.Visible : Visibility.Collapsed;
        AskCMenuItem.Visibility = settings.ModelCEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetBusyUi(bool busy)
    {
        LibraryButton.IsEnabled = !busy;
        LibraryItemButton.IsEnabled = !busy;
        OpenTabButton.IsEnabled = !busy && SourceCombo.SelectedItem is SourceChoice { Kind: SourceKind.LibraryItem or SourceKind.File };
        ArticleButton.IsEnabled = !busy && WriteArticle is not null && !string.IsNullOrWhiteSpace(_documentMarkdown);
        SkillButton.IsEnabled = !busy;
        GuidanceCheck.IsEnabled = !busy;
        MemoryCheck.IsEnabled = !busy;
        WebSearchCheck.IsEnabled = !busy;
        WebProviderCombo.IsEnabled = !busy && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = !busy && WebSearchCheck.IsChecked == true;
        SourceCombo.IsEnabled = !busy;
        QuoteBox.IsEnabled = !busy;
        QuoteButton.IsEnabled = !busy;
        ScienceCheckButton.IsEnabled = !busy;
        ClearQuoteButton.IsEnabled = !busy;
        SetAskEnabled(!busy);
        UserInput.IsEnabled = !busy;
        AgentCombo.IsEnabled = !busy;
        NotesButton.IsEnabled = !busy && _session is not null && _session.Turns.Count > 0;
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.Turns.Count > 0;
        InsertButton.IsEnabled = !busy && !string.IsNullOrWhiteSpace(_lastAgentReply);
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Cursor = null;
    }

    private void SetAskEnabled(bool enabled)
    {
        var settings = AppSettings.Load();
        SendButton.IsEnabled = enabled && settings.CanUseAnyModel();
        AskAButton.IsEnabled = enabled && settings.CanUseModelA();
        AskBButton.IsEnabled = enabled && settings.CanUseModelB();
        AskCButton.Visibility = settings.ModelCEnabled ? Visibility.Visible : Visibility.Collapsed;
        AskCButton.IsEnabled = enabled && settings.CanUseModelC();
        AskBothButton.IsEnabled = enabled && settings.CanUseModelA() && settings.CanUseModelB();
    }

    private enum SourceKind
    {
        CurrentTab,
        OpenTab,
        LibraryItem,
        File,
    }

    private sealed record SourceChoice(
        string Label,
        SourceKind Kind,
        string? TabKey = null,
        string? ProjectId = null,
        string? ItemId = null);
}
