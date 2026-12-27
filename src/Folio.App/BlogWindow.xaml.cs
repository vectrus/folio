using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;
using Folio.App.Theme;
using Folio.App.Voice;

namespace Folio.App;

public partial class BlogWindow : Window
{
    private string _documentTitle;
    private string _documentMarkdown;
    private readonly Action<string> _openNotesTab;
    private BlogPostService? _session;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _uiReady;
    private bool _attachLibrary;
    private string? _attachProjectId;
    private IReadOnlyList<string> _attachItemIds = Array.Empty<string>();
    private bool _suppressPairEvents;
    private readonly SessionSourceBag _sources = new();

    public BlogWindow(
        string documentTitle,
        string documentMarkdown,
        Action<string> openNotesTab,
        string? initialBrief = null)
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        _uiReady = true;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _openNotesTab = openNotesTab;

        LanguageCombo.Items.Add("Nederlands");
        LanguageCombo.Items.Add("English");
        LanguageCombo.SelectedIndex = 0;
        LoadStyle();
        if (!string.IsNullOrWhiteSpace(initialBrief))
        {
            BriefBox.Text = initialBrief.Trim();
        }

        SearchQueriesBox.Text = _documentTitle;
        InitWebProviderCombo();
        InitModelPairCombos();
        RefreshHeader();
        RefreshSourceUi();
        RefreshBasedOn();

        var settings = AppSettings.Load();
        if (!settings.CanRedTeam())
        {
            StatusText.Text = ModelPairUi.DualModelNeedKeysMessage("A blog draft");
            StartButton.IsEnabled = false;
        }
        else
        {
            StatusText.Text = string.IsNullOrWhiteSpace(initialBrief)
                ? "Optional brief and examples from you, then Start. A writes the draft; B checks sources, introductions, and tone. Nothing is published."
                : "Saved note loaded as the article idea. Add examples if you have them, then Start. Nothing is published.";
            RefreshStartAvailability();
        }

        WebSearch_Changed(this, new RoutedEventArgs());
        RefreshPasteUi();
    }

    /// <summary>Tabs that are open in the main window, for the document list.</summary>
    public Func<IReadOnlyList<DiscussTabSnapshot>>? OpenDocuments { get; init; }

    /// <summary>Shows a saved article in a tab that saves back to it.</summary>
    public Action<string, string, LibraryItemRef>? OpenLibraryItem { get; init; }

    private LibraryItemRef? _documentItem;
    private LibraryItemRef? _article;
    private IReadOnlyList<string> _inputItemIds = [];

    /// <summary>Fills the session from research, a discussion, or a library item. Starts nothing.</summary>
    public void Prefill(ArticleInput input, LibraryItemRef? documentItem = null)
    {
        _documentTitle = string.IsNullOrWhiteSpace(input.Title) ? "Untitled" : input.Title;
        _documentMarkdown = input.Markdown;
        _documentItem = documentItem;
        _inputItemIds = input.SourceItemIds;
        foreach (SessionSource source in input.Sources)
        {
            _sources.TryAdd(source);
        }

        _sources.AddFurtherReading(input.Links);
        SearchQueriesBox.Text = _documentTitle;
        RefreshHeader();
        RefreshSourceUi();
        RefreshBasedOn();
        if (StartButton.IsEnabled)
        {
            StatusText.Text = input.Sources.Count == 0
                ? "The document is loaded. Say what the article is about, then press Start."
                : $"The document and {input.Sources.Count} source(s) are loaded. Say what the article is about, then press Start.";
        }
    }

    private void RefreshBasedOn()
    {
        bool empty = string.IsNullOrWhiteSpace(_documentMarkdown);
        BasedOnText.Text = empty
            ? "No document. The article starts from your brief and the sources on the left."
            : $"{_documentTitle} · {_documentMarkdown.Length:N0} characters";
        NoDocumentButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ChooseDocuments_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            return;
        }

        var dialog = new DocumentPickDialog(
            "What is the article based on?",
            "Any research, discussion, note, or other document. The first one you choose becomes the main document; the others become sources.",
            several: true,
            OpenDocuments?.Invoke())
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true || dialog.Picked.Count == 0)
        {
            return;
        }

        PickedDocument main = dialog.Picked[0];
        Prefill(
            new ArticleInput(
                main.Title,
                main.Markdown,
                dialog.Picked.Skip(1).Select(p => p.ToSource()).ToList(),
                [],
                dialog.Picked.Select(p => p.Library?.ItemId).OfType<string>().ToList()),
            main.Library);
    }

    private void NoDocument_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && _session is null)
        {
            Prefill(new ArticleInput("Untitled", string.Empty, [], [], []));
        }
    }

    private void SaveArticle_Click(object sender, RoutedEventArgs e)
    {
        if (_session?.BuildArticleMarkdown() is not { } article)
        {
            StatusText.Text = "There is no draft to save yet.";
            return;
        }

        try
        {
            string title = ArticleStore.TitleOf(article, _documentTitle);
            var ids = _inputItemIds
                .Concat(_sources.Sources.Select(s => s.LibraryItemId).OfType<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            _article = ArticleStore.FromSettings().SaveDraft(title, article, ids, _article);
            OpenLibraryItem?.Invoke(article, title, _article);
            StatusText.Text =
                $"Saved \"{title}\" under Article drafts and opened it as a tab. When it is out, choose Library > Mark as published.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("BlogWindow.SaveArticle", ex);
            StatusText.Text = ex.Message;
        }
    }

    private string SelectedLanguage =>
        LanguageCombo.SelectedIndex == 1 ? "en" : "nl";

    private void InitModelPairCombos()
    {
        var settings = AppSettings.Load();
        _suppressPairEvents = true;
        ModelPairUi.FillPairCombos(PrimaryModelCombo, PartnerModelCombo, settings, settings.BlogPair());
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

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _session is not null)
        {
            return;
        }

        LoadStyle();
    }

    /// <summary>The saved profile and own texts for the chosen language.</summary>
    private void LoadStyle()
    {
        var style = VoiceProfileStore.FromSettings();
        VoiceBox.Text = style.LoadProfile(SelectedLanguage);
        int samples = style.ListSamples(SelectedLanguage).Count;
        UseSamplesCheck.IsEnabled = samples > 0;
        UseSamplesCheck.Content = samples == 0
            ? "No own texts added yet"
            : $"Use your own texts as examples of style ({samples})";
    }

    private void StyleAndVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            return;
        }

        new VoiceWindow(SelectedLanguage) { Owner = this }.ShowDialog();
        LoadStyle();
    }

    private void ReadAloud_Click(object sender, RoutedEventArgs e)
    {
        string? draft = _session?.BuildArticleMarkdown();
        if (string.IsNullOrWhiteSpace(draft))
        {
            StatusText.Text = "There is no draft to read yet.";
            return;
        }

        new ReadAloudWindow(_documentTitle, draft, SelectedLanguage) { Owner = this }.ShowDialog();
    }

    private void ResetVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            return;
        }

        VoiceBox.Text = BlogVoice.DefaultProfile(SelectedLanguage);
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
    }

    private void SavedNote_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "A saved note can only be chosen before a blog draft starts.",
                "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new QuickNotePickDialog { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedNote is null)
        {
            return;
        }

        var note = dialog.SelectedNote;
        BriefBox.Text = string.IsNullOrWhiteSpace(note.Title)
            ? note.Body
            : note.Title.Trim() + "\n\n" + note.Body.Trim();

        if (string.IsNullOrWhiteSpace(_documentMarkdown))
        {
            _documentTitle = note.Title;
            _documentMarkdown = note.Body;
            RefreshHeader();
            RefreshBasedOn();
        }

        ContextStatusText.Text = $"Using saved note \"{note.Title}\" as the article idea. Start still waits for you.";
        StatusText.Text = "Saved note loaded into the brief. Press Start when you want a draft.";
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "Library attach can only be changed before a blog draft starts.",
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
        ContextStatusText.Text = _attachLibrary
            ? "Library context will be included after Start. Moral stays on."
            : "Opening this window starts nothing. The draft stays unpublished.";
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var added = await SessionSourceIngest.PickFilesAsync(this, SaveSourcesToMemoryCheck.IsChecked == true);
        AddSources(added, added.Count == 0 ? null : $"Added {added.Count} file(s) as session sources.");
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var added = await SessionSourceIngest.PickUrlAsync(this, SaveSourcesToMemoryCheck.IsChecked == true);
        if (added is null)
        {
            return;
        }

        AddSources(new[] { added }, "URL added as a session source. The agents can read it.");
    }

    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var added = SessionSourceIngest.PickText(this, SaveSourcesToMemoryCheck.IsChecked == true);
        if (added is null)
        {
            return;
        }

        AddSources(new[] { added }, "Pasted text added as a session source. The agents can read it.");
    }

    private void AddPasteContext_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            return;
        }

        if (!ConsumePasteContext())
        {
            StatusText.Text = "Paste some Markdown or extra context first.";
        }
    }

    private bool ConsumePasteContext()
    {
        string markdown = (PasteContextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return false;
        }

        var added = SessionSourceIngest.FromPastedText(null, markdown, SaveSourcesToMemoryCheck.IsChecked == true);
        if (added is null)
        {
            return false;
        }

        AddSources(new[] { added }, "Pasted Markdown added as a session source. The agents can read it.");
        PasteContextBox.Clear();
        return true;
    }

    private void RefreshPasteUi()
    {
        bool showPaste = _session is null;
        SavedNoteButton.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        foreach (Button after in new[] { SaveArticleButton, ReadAloudButton, NotesButton, SaveLibraryButton })
        {
            after.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        }

        BeforeDraftPanel.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        PasteContextPanel.Visibility = Visibility.Visible;
        TranscriptHost.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        UserInput.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        StartButton.Style = (Style)FindResource(showPaste ? "FolioPrimaryButton" : "FolioQuietButton");
        AskBothButton.Style = (Style)FindResource(showPaste ? "FolioStandardButton" : "FolioPrimaryButton");
        PasteExpander.Header = string.IsNullOrWhiteSpace(PasteContextBox.Text)
            ? "Paste extra text"
            : "Paste extra text · added as a source when you start";
        PasteContextBox.IsEnabled = showPaste && !_busy;
        AddPasteContextButton.IsEnabled = showPaste && !_busy;
    }

    private void SearchMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new MemorySearchDialog(
            string.IsNullOrWhiteSpace(BriefBox.Text) ? _documentTitle : BriefBox.Text,
            pickForSession: true)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true || dialog.SelectedSources.Count == 0)
        {
            return;
        }

        AddSources(dialog.SelectedSources, $"Added {dialog.SelectedSources.Count} memory item(s) to this session.");
    }

    private void MemoryMap_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var store = LibraryStore.FromSettings();
        var dialog = new MemoryWindow(
            (markdown, title) => _openNotesTab(markdown),
            store,
            sources => AddSources(sources, $"Added {sources.Count} memory item(s) to this session."))
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void SearchLinks_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new LinkSearchDialog(
            string.IsNullOrWhiteSpace(SearchQueriesBox.Text)
                ? (string.IsNullOrWhiteSpace(BriefBox.Text) ? _documentTitle : BriefBox.Text)
                : SearchQueriesBox.Text,
            SaveSourcesToMemoryCheck.IsChecked == true)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _sources.AddFurtherReading(dialog.FurtherReading);
        AddSources(dialog.AddedSources, dialog.AddedSources.Count > 0
            ? $"Added {dialog.AddedSources.Count} link source(s) and further-reading links."
            : "Further-reading links added.");
    }

    private void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var selected = SessionWindowSupport.SelectedSources(SourceList);
        if (selected.Count == 0)
        {
            StatusText.Text = "Select one or more session sources to remove.";
            return;
        }

        foreach (var source in selected)
        {
            _sources.Remove(source.Id);
        }

        RefreshSourceUi();
        PushSourcesToSession();
        RecordSessionRemoval(
            "Removed session source(s): " + string.Join("; ", selected.Select(s => s.Title)) +
            ". Do not use them in later answers or notes.");
        StatusText.Text = selected.Count == 1
            ? "Session source removed. Later answers and notes will not use it."
            : $"{selected.Count} session sources removed. Later answers and notes will not use them.";
    }

    private void RemoveFurtherReading_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var selected = SessionWindowSupport.SelectedFurtherReading(FurtherReadingList);
        if (selected.Count == 0)
        {
            StatusText.Text = "Select one or more further-reading links to remove.";
            return;
        }

        foreach (var hit in selected)
        {
            _sources.RemoveFurtherReading(hit.Url);
        }

        RefreshSourceUi();
        PushSourcesToSession();
        RecordSessionRemoval(
            "Removed further reading: " + string.Join("; ", selected.Select(h => h.Url)) +
            ". Do not cite these links in later answers or notes.");
        StatusText.Text = selected.Count == 1
            ? "Further-reading link removed. Later answers and notes will not use it."
            : $"{selected.Count} further-reading links removed. Later answers and notes will not use them.";
    }

    private void RecordSessionRemoval(string message)
    {
        if (_session is null || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        _session.AddUserTurn(message);
        AppendTurn(_session.Turns[^1]);
    }

    private void OpenFurtherReading_Click(object sender, RoutedEventArgs e) =>
        SessionWindowSupport.OpenFurtherReading(this, FurtherReadingList);

    private void FurtherReadingList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        SessionWindowSupport.OpenFurtherReading(this, FurtherReadingList);

    private async void AddFurtherReadingSource_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var source = await SessionWindowSupport.AddFurtherReadingAsSourceAsync(
            this,
            FurtherReadingList,
            SaveSourcesToMemoryCheck.IsChecked == true);
        if (source is not null)
        {
            AddSources(new[] { source }, "Further-reading page added as a session source.");
        }
    }

    private void AddSources(IEnumerable<SessionSource> sources, string? status)
    {
        foreach (var source in sources)
        {
            _sources.TryAdd(source);
        }

        RefreshSourceUi();
        PushSourcesToSession();
        if (!string.IsNullOrWhiteSpace(status))
        {
            StatusText.Text = status;
        }
    }

    private void RefreshSourceUi()
    {
        SessionWindowSupport.RefreshSourceList(SourceList, _sources);
        SessionWindowSupport.RefreshFurtherReadingList(FurtherReadingList, _sources);
        PreferLocalCheck.Visibility = LocalCheckSource.IsAttached(_sources) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PushSourcesToSession()
    {
        if (_session is null)
        {
            return;
        }

        var settings = AppSettings.Load();
        int budget = Math.Max(2_000, settings.ClampMaxInputCharacters() / 3);
        _session.UpdateAssistContext(
            sessionSourcesContext: _sources.FormatSourcesMarkdown(budget),
            furtherReadingContext: _sources.FormatFurtherReadingMarkdown(),
            localCheckInstruction: LocalCheckInstruction);
    }

    internal ScienceCheckRequest? DraftScienceRequest(TextBox source, string label) =>
        ScienceRequest(source.SelectedText, $"Selection in the draft by {label}", "Select part of the draft first.");

    /// <summary>Text selected in the editor when this window opened.</summary>
    internal string EditorSelection
    {
        get => _editorSelection;
        set
        {
            _editorSelection = value ?? string.Empty;
            CheckEditorSelectionMenuItem.IsEnabled = !string.IsNullOrWhiteSpace(_editorSelection);
        }
    }

    private string _editorSelection = string.Empty;

    private string LocalCheckInstruction =>
        LocalCheckSource.InstructionFor(_sources, PreferLocalCheck.IsChecked == true);

    private void PreferLocalCheck_Click(object sender, RoutedEventArgs e) => PushSourcesToSession();

    private void CheckEditorSelection_Click(object sender, RoutedEventArgs e) =>
        ShowScienceCheck(ScienceRequest(_editorSelection, "Selection", "Select text in the editor before opening this window."));

    private void CheckDocument_Click(object sender, RoutedEventArgs e) =>
        ShowScienceCheck(ScienceRequest(_documentMarkdown, "Current document", "This document is empty."));

    private void ShowScienceCheck(ScienceCheckRequest? request)
    {
        if (_busy || request is null)
        {
            return;
        }

        new ScienceCheckWindow(request) { Owner = this }.ShowDialog();
    }

    /// <summary>Null, with the reason in the status line, when there is no text.</summary>
    internal ScienceCheckRequest? ScienceRequest(string? text, string scope, string emptyMessage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = emptyMessage;
            return null;
        }

        return new ScienceCheckRequest(_documentTitle, scope, text)
        {
            AddAsSource = report => AddSources(
                [LocalCheckSource.From(report)],
                "Added the local science check to this session. Nothing was started."),
        };
    }

    private readonly string _recoveryId = Guid.NewGuid().ToString("N");

    /// <summary>A round costs time and money, so its text survives a crash until this window closes.</summary>
    private void KeepForRecovery()
    {
        if (_session is not null)
        {
            RecoveryStore.Keep(_recoveryId, "Blog draft: " + _documentTitle, null, _session.BuildNotesMarkdown());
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
        var body = new TextBox
        {
            Text = turn.Text,
            TextWrapping = TextWrapping.Wrap,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (turn.Speaker.IsModelSpeaker())
        {
            var check = new Button
            {
                Content = "Check science",
                ToolTip = "Checks the selected numbers, units, and formulas on this computer. No model is used.",
            };
            check.Click += (_, _) => ShowScienceCheck(DraftScienceRequest(body, turn.Label));
            DockPanel.SetDock(check, Dock.Right);
            header.Children.Add(check);
        }

        header.Children.Add(new TextBlock
        {
            Text = $"{turn.Label} · {turn.At:HH:mm:ss}",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(header);
        stack.Children.Add(body);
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

        settings.RememberBlogPair(pair);
        try { settings.Save(); } catch { /* best effort */ }

        string brief = (BriefBox.Text ?? string.Empty).Trim();
        string? refuse = BlogPostService.RefuseIfCannotStart(_documentMarkdown, brief);
        if (refuse is not null)
        {
            StatusText.Text = refuse;
            MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();
        TranscriptPanel.Children.Clear();

        try
        {
            ConsumePasteContext();
            int sourceBudget = Math.Max(2_000, settings.ClampMaxInputCharacters() / 3);
            string document = LocalOnlyText.ForPrompt(_documentItem, _documentMarkdown);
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
                memoryQueryText: _sources.CombinedSearchText(
                    _documentTitle,
                    _documentMarkdown + "\n\n" + (BriefBox.Text ?? string.Empty)),
                webSearchFallbackQuery: string.IsNullOrWhiteSpace(BriefBox.Text) ? _documentTitle : BriefBox.Text.Trim(),
                packDocumentMarkdown: string.IsNullOrWhiteSpace(_documentMarkdown) ? (BriefBox.Text ?? "brief") : document,
                includeWebSearchWarnings: false,
                onStatus: status => StatusText.Text = status,
                sessionSourcesMarkdown: _sources.FormatSourcesMarkdown(sourceBudget),
                furtherReadingMarkdown: _sources.FormatFurtherReadingMarkdown());
            if (packed.WebHits is { Count: > 0 })
            {
                _sources.AddFurtherReading(packed.WebHits);
                packed = packed with { FurtherReadingMarkdown = _sources.FormatFurtherReadingMarkdown() };
            }

            RefreshSourceUi();
            _session = new BlogPostService(
                settings,
                _documentTitle,
                document,
                brief,
                ExamplesBox.Text,
                VoiceBox.Text,
                SelectedLanguage,
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                pair: pair,
                sessionSourcesContext: packed.SessionSourcesMarkdown,
                furtherReadingContext: packed.FurtherReadingMarkdown,
                localCheckInstruction: LocalCheckInstruction,
                writingSamples: UseSamplesCheck.IsChecked == true
                    ? VoiceProfileStore.FromSettings(settings).BuildSamplesPrompt(SelectedLanguage)
                    : null);

            StatusText.Text = packed.StatusSummary + " Model A writing the draft…";
            AppendTurn(await _session.RunPrimaryDraftAsync(_cts.Token));

            StatusText.Text = "Model B checking sources, introductions, and tone…";
            AppendTurn(await _session.RunVerificationPassAsync(_cts.Token));

            StatusText.Text = "Draft round done. Ask follow-ups below. Nothing is published.";
            RefreshPasteUi();
            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = _session.OpeningRoundComplete;
            ReadAloudButton.IsEnabled = NotesButton.IsEnabled;
            SaveArticleButton.IsEnabled = NotesButton.IsEnabled;
            SaveLibraryButton.IsEnabled = _session.OpeningRoundComplete;
            StartButton.Content = "Restart blog draft";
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
        if (ResearchModeInfo.IsFollowUpEmpty(message))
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

            if (MemoryCheck.IsChecked == true)
            {
                string memory = await SessionWindowSupport.RefreshMemoryMarkdownAsync(
                    AppSettings.Load(),
                    _sources.CombinedSearchText(_documentTitle, _documentMarkdown) + "\n\n" + message,
                    message,
                    includeMemory: true,
                    _cts.Token);
                _session.UpdateAssistContext(memoryContext: memory);
            }

            PushSourcesToSession();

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

            StatusText.Text = "Ready for another question. The draft stays unpublished.";
            NotesButton.IsEnabled = true;
            ReadAloudButton.IsEnabled = NotesButton.IsEnabled;
            SaveArticleButton.IsEnabled = NotesButton.IsEnabled;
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
            $"Blog draft: {_documentTitle}",
            _session.BuildNotesMarkdown(),
            LibraryItemKind.Blog,
            preferredProjectId: _attachProjectId,
            derivedFromItemIds: _inputItemIds,
            createdBy: LibraryCreatedBy.Blog)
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

    private void AddMenu_Click(object sender, RoutedEventArgs e)
    {
        if (AddMenuButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = AddMenuButton;
            menu.IsOpen = true;
        }
    }

    private void SetupToggle_Click(object sender, RoutedEventArgs e)
    {
        bool hide = SetupPanel.Visibility == Visibility.Visible;
        SetupPanel.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        SetupColumn.Width = hide ? new GridLength(0) : new GridLength(288);
    }

    private void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RemoveSourceButton.Visibility = SourceList.SelectedItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PasteContextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        PasteExpander.Header = string.IsNullOrWhiteSpace(PasteContextBox.Text)
            ? "Paste extra text"
            : "Paste extra text · added as a source when you start";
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

    internal void SetBusyForTests(bool busy)
    {
        _busy = busy;
        _cts = busy ? new CancellationTokenSource() : null;
        SetBusyUi(busy);
    }

    internal CancellationTokenSource? TokenForTests => _cts;
    internal string BriefForTests => BriefBox.Text;
    internal void StopForTests() => Stop_Click(this, new RoutedEventArgs());
    internal void CloseForTests() => Close_Click(this, new RoutedEventArgs());

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy && (_session is not null || AppSettings.Load().CanUsePair(SelectedPair()));
        PrimaryModelCombo.IsEnabled = !busy && _session is null;
        PartnerModelCombo.IsEnabled = !busy && _session is null;
        LibraryButton.IsEnabled = !busy && _session is null;
        SavedNoteButton.IsEnabled = !busy && _session is null;
        AddFileButton.IsEnabled = !busy;
        AddUrlButton.IsEnabled = !busy;
        AddTextButton.IsEnabled = !busy;
        SearchMemoryButton.IsEnabled = !busy;
        SearchLinksButton.IsEnabled = !busy;
        RemoveSourceButton.IsEnabled = !busy;
        RemoveFurtherReadingButton.IsEnabled = !busy;
        SaveSourcesToMemoryCheck.IsEnabled = !busy;
        LanguageCombo.IsEnabled = !busy && _session is null;
        BriefBox.IsEnabled = !busy && _session is null;
        ExamplesBox.IsEnabled = !busy && _session is null;
        VoiceBox.IsEnabled = !busy && _session is null;
        GuidanceCheck.IsEnabled = !busy && _session is null;
        MemoryCheck.IsEnabled = !busy && _session is null;
        WebSearchCheck.IsEnabled = !busy && _session is null;
        WebProviderCombo.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = !busy && _session is null && WebSearchCheck.IsChecked == true;
        AskBothButton.IsEnabled = !busy && _session is not null;
        AskAButton.IsEnabled = !busy && _session is not null;
        AskBButton.IsEnabled = !busy && _session is not null;
        NotesButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        ReadAloudButton.IsEnabled = NotesButton.IsEnabled;
        SaveArticleButton.IsEnabled = NotesButton.IsEnabled;
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        UserInput.IsEnabled = !busy && _session is not null;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshPasteUi();
        Cursor = null;
    }
}
