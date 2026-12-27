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

        BuildCheckCards();
        if (StartButton.IsEnabled)
        {
            StatusText.Text = string.IsNullOrWhiteSpace(initialBrief)
                ? "Say what the article is about, then press Start. After the draft you edit, discuss, and check as often as you want."
                : "Saved note loaded as the article idea. Add examples if you have them, then press Start.";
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

    private readonly List<string> _recoveredSourceIds = [];
    private string? _documentFile;

    /// <summary>
    /// Fills the session from research, a discussion, or a library item. Sources that Folio recorded for
    /// this text come along. Starts nothing.
    /// </summary>
    public void Prefill(
        ArticleInput input,
        LibraryItemRef? documentItem = null,
        string? documentFile = null,
        string? researchSessionId = null)
    {
        _documentTitle = string.IsNullOrWhiteSpace(input.Title) ? "Untitled" : input.Title;
        _documentMarkdown = input.Markdown;
        _documentItem = documentItem;
        _documentFile = documentFile;
        _article = null;
        _inputItemIds = input.SourceItemIds;
        _dismissedItemIds.Clear();
        foreach (string id in _recoveredSourceIds)
        {
            // They belonged to the document that was chosen before.
            _sources.Remove(id);
        }

        _recoveredSourceIds.Clear();
        foreach (SessionSource source in input.Sources)
        {
            _sources.TryAdd(source);
        }

        _sources.AddFurtherReading(input.Links);
        string message = RecoverSources(documentItem, documentFile, researchSessionId);
        string fromLibrary = AttachNamedDocuments(FindNamedDocuments(_documentMarkdown)());
        if (fromLibrary.Length > 0)
        {
            // What is attached matters more than what an old record lacks.
            message = _recoveredFromRecord ? message + " " + fromLibrary : fromLibrary;
            SourcesNote.Text = message;
        }

        SearchQueriesBox.Text = _documentTitle;
        FurtherReadingExpander.IsExpanded = _sources.FurtherReading.Count > 0;
        RefreshHeader();
        RefreshSourceUi();
        RefreshBasedOn();
        if (StartButton.IsEnabled)
        {
            StatusText.Text = message.Length > 0
                ? message + " Say what the article is about, then press Start."
                : input.Sources.Count == 0
                    ? "The document is loaded. Say what the article is about, then press Start."
                    : $"The document and {input.Sources.Count} source(s) are loaded. Say what the article is about, then press Start.";
        }
    }

    private string RecoverSources(LibraryItemRef? documentItem, string? documentFile, string? researchSessionId)
    {
        RecoveredSources found = RecoveredSources.None;
        if (!string.IsNullOrWhiteSpace(_documentMarkdown))
        {
            try
            {
                found = ResearchSourceFinder.Find(
                    LibraryStore.FromSettings(), _documentMarkdown, documentItem, documentFile, researchSessionId);
            }
            catch (Exception ex)
            {
                CrashLog.Write("BlogWindow.RecoverSources", ex);
                found = RecoveredSources.None with { Message = "Folio could not read the sources of this text: " + ex.Message };
            }
        }

        _recoveredFromRecord = found.Sources.Count > 0;
        foreach (SessionSource source in found.Sources.Where(_sources.TryAdd))
        {
            _recoveredSourceIds.Add(source.Id);
        }

        _sources.AddFurtherReading(found.Links);
        SourcesNote.Text = found.Message;
        SourcesNote.Visibility = found.Message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        return found.Message;
    }

    /// <summary>Sources that the person removed. Folio does not add them again for this document.</summary>
    private readonly HashSet<string> _dismissedItemIds = new(StringComparer.OrdinalIgnoreCase);
    private bool _recoveredFromRecord;

    /// <summary>
    /// Library documents that this text names and that are not attached yet. Research often names a book or
    /// a letter that is saved in another project. Safe to call away from the window's thread.
    /// </summary>
    private Func<IReadOnlyList<SessionSource>> FindNamedDocuments(string text)
    {
        if (MemoryCheck.IsChecked != true)
        {
            return () => [];
        }

        List<string> skip = [.. InputItemIds(), .. _dismissedItemIds, .. new[] { _documentItem?.ItemId, _article?.ItemId }.OfType<string>()];
        string title = _documentTitle;
        string document = _documentMarkdown;
        string? project = _documentItem?.ProjectId;
        return () =>
        {
            try
            {
                return LibraryMentionFinder.FindForArticle(LibraryStore.FromSettings(), text, skip, title, document, project);
            }
            catch (Exception ex)
            {
                CrashLog.Write("BlogWindow.FindNamedDocuments", ex);
                return [];
            }
        };
    }

    private string AttachNamedDocuments(IReadOnlyList<SessionSource> found)
    {
        List<SessionSource> added = found.Where(_sources.TryAdd).ToList();
        if (added.Count == 0)
        {
            return string.Empty;
        }

        _recoveredSourceIds.AddRange(added.Select(s => s.Id));
        RefreshSourceUi();
        PushSourcesToSession();
        string note = "Added from your library, because the text names it: " +
                      string.Join(", ", added.Select(s => $"\"{Shorten(s.Title, 60)}\"")) + ".";
        // The status line changes during a round; this stays above the list.
        SourcesNote.Text = note;
        SourcesNote.Visibility = Visibility.Visible;
        return note;
    }

    /// <summary>Items that the prompt already holds in full need no passages from memory as well.</summary>
    private MemoryReach ReachForArticle(int sourceBudget)
    {
        IEnumerable<string?> known = [_documentItem?.ItemId, _article?.ItemId];
        if (_sources.CountShortened(sourceBudget) == 0)
        {
            known = known.Concat(_sources.Sources.Select(s => s.LibraryItemId));
        }

        return MemoryReach.ForArticle(known.OfType<string>().ToList());
    }

    private void RefreshBasedOn()
    {
        bool empty = string.IsNullOrWhiteSpace(_documentMarkdown);
        BasedOnText.Text = empty
            ? "No document. The article starts from your brief and the sources on the left."
            : $"{_documentTitle} · {_documentMarkdown.Length:N0} characters";
        NoDocumentButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EditDocumentButton.Visibility = NoDocumentButton.Visibility;
    }

    private void ChooseDocuments_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !InSetup)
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
        if (!_busy && InSetup)
        {
            Prefill(new ArticleInput("Untitled", string.Empty, [], [], []));
        }
    }

    private void SaveArticle_Click(object sender, RoutedEventArgs e) => SaveArticle();

    private bool SaveArticle()
    {
        if (_session?.BuildArticleMarkdown() is not { } article)
        {
            StatusText.Text = "There is no article to save yet.";
            return false;
        }

        try
        {
            string title = ArticleStore.TitleOf(article, _documentTitle);
            var articles = ArticleStore.FromSettings();
            _article = articles.SaveDraft(title, article, InputItemIds(), _article ?? ArticleBeingEdited(articles),
                _editsDocument ? _documentFile : null);
            _savedArticle = article;
            KeepArticleSources(articles.Library, _article);
            _pointsItemId = _article.ItemId;
            KeepPoints();
            RecoveryStore.Forget(_articleRecoveryId);
            OpenLibraryItem?.Invoke(article, title, _article);
            StatusText.Text = articles.Library.GetProject(_article.ProjectId)?.Role == ArticleStore.PublishedRole
                ? $"Saved \"{title}\" over the article in {ArticleStore.PublishedProjectName}. The version on your website does not change."
                : $"Saved \"{title}\" under Article drafts and opened it as a tab. When it is out, choose Library > Mark as published.";
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("BlogWindow.SaveArticle", ex);
            StatusText.Text = ex.Message;
            return false;
        }
    }

    /// <summary>An article from the library is saved over itself. Any other text gives a new article.</summary>
    private LibraryItemRef? ArticleBeingEdited(ArticleStore articles)
    {
        LibraryItemRef? item = _editsDocument && _documentItem is not null
            ? LibraryItemSaver.Resolve(articles.Library, _documentItem)
            : null;
        return item is not null &&
               articles.Library.GetProject(item.ProjectId)?.Role is ArticleStore.DraftRole or ArticleStore.PublishedRole
            ? item
            : null;
    }

    /// <summary>Opening Blog post on the saved article later brings the same sources back.</summary>
    private void KeepArticleSources(LibraryStore store, LibraryItemRef article)
    {
        try
        {
            SessionSource? document = _editsDocument || string.IsNullOrWhiteSpace(_documentMarkdown)
                ? null
                : new SessionSource(
                    _documentTitle,
                    _documentItem is null ? SessionSourceKind.Text : SessionSourceKind.Library,
                    _documentMarkdown,
                    libraryProjectId: _documentItem?.ProjectId,
                    libraryItemId: _documentItem?.ItemId);
            new ResearchOriginStore(store).Keep(article.ItemId, document, _sources.Sources, _sources.FurtherReading);
        }
        catch (Exception ex)
        {
            CrashLog.Write("BlogWindow.KeepArticleSources", ex);
        }
    }

    private List<string> InputItemIds() =>
        _inputItemIds
            // An article is not made from itself.
            .Where(id => !_editsDocument || !string.Equals(id, _documentItem?.ItemId, StringComparison.OrdinalIgnoreCase))
            .Concat(_sources.Sources.Select(s => s.LibraryItemId).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private string SelectedLanguage =>
        LanguageCombo.SelectedIndex == 1 ? "en" : "nl";

    private void InitModelPairCombos()
    {
        var settings = AppSettings.Load();
        _suppressPairEvents = true;
        ModelPairUi.FillOptionalPairCombos(
            PrimaryModelCombo, PartnerModelCombo, settings, settings.BlogPair(), settings.BlogUsesSecondModel);
        _suppressPairEvents = false;
        RefreshStartAvailability();
    }

    private ModelPair SelectedPair() =>
        ModelPairUi.SelectedOptionalPair(PrimaryModelCombo, PartnerModelCombo, AppSettings.Load());

    private void ModelPair_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _suppressPairEvents)
        {
            return;
        }

        _session?.UsePair(SelectedPair());
        RefreshHeader();
        RefreshStartAvailability();
        SetBusyUi(_busy);
    }

    private void RefreshStartAvailability()
    {
        string? problem = ModelPairUi.OptionalPairProblem(AppSettings.Load(), SelectedPair());
        StartButton.IsEnabled = !_busy && (problem is null || !InSetup);
        if (problem is not null && !_busy)
        {
            StatusText.Text = problem;
        }
    }

    private void RefreshHeader()
    {
        var settings = AppSettings.Load();
        SessionHeader.Show(HeaderText, _documentTitle, ModelPairUi.OptionalHeaderLine(settings, SelectedPair()));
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
        if (!_uiReady || !InSetup)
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
        if (_busy || !InSetup)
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
        if (_busy || !InSetup)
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
        if (_busy || !InSetup)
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
        if (_busy)
        {
            return;
        }

        var picked = SessionWindowSupport.PickLibrarySources(this);
        if (picked.Count > 0)
        {
            AddSources(picked, $"Added {picked.Count} library document(s) as sources.");
        }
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
        if (_busy || !InSetup)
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
        bool showPaste = InSetup;
        SavedNoteButton.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        foreach (Button after in new[] { SaveArticleButton, ReadAloudButton, NotesButton, SaveLibraryButton })
        {
            after.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        }

        BeforeDraftScroll.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        ArticlePanel.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        BackToArticleButton.Visibility = showPaste && _session is not null ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = showPaste ? "Start blog draft" : "New draft…";
        StartButton.Style = (Style)FindResource(showPaste ? "FolioPrimaryButton" : "FolioQuietButton");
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
            if (source.LibraryItemId is not null)
            {
                _dismissedItemIds.Add(source.LibraryItemId);
            }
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
        List<SessionSource> asked = sources.ToList();
        int added = asked.Count(_sources.TryAdd);

        RefreshSourceUi();
        PushSourcesToSession();
        if (!string.IsNullOrWhiteSpace(status))
        {
            StatusText.Text = SessionWindowSupport.AddedStatus(status, asked.Count, added, _sources);
        }
    }

    private void RefreshSourceUi()
    {
        SessionWindowSupport.RefreshSourceList(SourceList, _sources);
        SessionWindowSupport.RefreshFurtherReadingList(FurtherReadingList, _sources);
        SourcesExpander.Header = _sources.Sources.Count == 0 ? "Sources" : $"Sources ({_sources.Sources.Count})";
        FurtherReadingExpander.Header =
            _sources.FurtherReading.Count == 0 ? "Further reading" : $"Further reading ({_sources.FurtherReading.Count})";
        PreferLocalCheck.Visibility = LocalCheckSource.IsAttached(_sources) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The room that a question has, so that every source keeps a share and the last one is not cut off.</summary>
    private int SourceBudgetAfterStart(AppSettings settings) =>
        BlogPostService.SourceBudgetForQuestion(settings, _session?.Pair ?? SelectedPair());

    private void PushSourcesToSession()
    {
        if (_session is null)
        {
            return;
        }

        int budget = SourceBudgetAfterStart(AppSettings.Load());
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

    private readonly string _articleRecoveryId = Guid.NewGuid().ToString("N");

    /// <summary>A round costs time and money, and so does writing. Both survive a crash until this window closes.</summary>
    private void KeepForRecovery()
    {
        if (_session is null)
        {
            return;
        }

        RecoveryStore.Keep(_recoveryId, "Blog draft: " + _documentTitle, null, _session.BuildNotesMarkdown());
        if (HasUnsavedArticle)
        {
            RecoveryStore.Keep(_articleRecoveryId, "Article: " + _documentTitle, null, _session.BuildArticleMarkdown()!, _article);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _recoveryTimer.Stop();
        RecoveryStore.Forget(_recoveryId);
        RecoveryStore.Forget(_articleRecoveryId);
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
        if (ModelPairUi.OptionalPairProblem(settings, pair) is { } problem)
        {
            MessageBox.Show(this, problem, "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!InSetup)
        {
            // Back to the first page, so the brief and the sources can change as well.
            _showSetup = true;
            SetBusyUi(false);
            StatusText.Text = "Change the brief or the sources, then press Start. Your article stays until you confirm.";
            return;
        }

        settings.BlogPrimarySlot = pair.Primary;
        settings.BlogUsesSecondModel = pair.IsDistinct;
        if (pair.IsDistinct)
        {
            settings.BlogPartnerSlot = pair.Partner;
        }

        try { settings.Save(); } catch { /* best effort */ }

        string? refuse = BlogPostService.RefuseIfCannotStart(_documentMarkdown, BriefBox.Text);
        if (refuse is not null)
        {
            StatusText.Text = refuse;
            MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_session is not null && !Confirm(
                "A new draft replaces the article in the editor, and the discussion and checks start again. " +
                "Ctrl+Z in the editor brings the old text back. Write a new draft?"))
        {
            return;
        }

        await RunBusyAsync(async cancellation =>
        {
            ConsumePasteContext();
            BlogPostService session = await CreateSessionAsync(settings, pair, webSearch: WebSearchCheck.IsChecked == true, cancellation);
            StatusText.Text += " Writing the draft…";
            string draft = await session.RunPrimaryDraftAsync(cancellation);
            ShowArticle(session, draft, editsDocument: false);
            StatusText.Text = "The draft is in the editor. Edit it, discuss it, and run the checks when you want. Nothing is published." +
                              (session.OmittedUrls.Count == 0
                                  ? string.Empty
                                  : $" Folio left out {session.OmittedUrls.Count} web address(es) that no source contains.");
        });
    }

    private async void EditDocument_Click(object sender, RoutedEventArgs e) => await EditDocumentAsync();

    /// <summary>The person's own text becomes the article. No model is asked.</summary>
    internal async Task EditDocumentAsync()
    {
        if (_busy || !InSetup || string.IsNullOrWhiteSpace(_documentMarkdown))
        {
            return;
        }

        if (_session is not null && !Confirm(
                "This replaces the article in the editor, and the discussion and checks start again. Go on?"))
        {
            return;
        }

        await RunBusyAsync(async cancellation =>
        {
            ConsumePasteContext();
            BlogPostService session = await CreateSessionAsync(AppSettings.Load(), SelectedPair(), webSearch: false, cancellation);
            session.StartFromDocument();
            _savedArticle = session.BuildArticleMarkdown();
            ShowArticle(session, session.Draft!, editsDocument: true);
            StatusText.Text = "Your text is in the editor. Edit it, discuss it, and run the checks when you want.";
        });
    }

    private async Task<BlogPostService> CreateSessionAsync(
        AppSettings settings, ModelPair pair, bool webSearch, CancellationToken cancellation)
    {
        string brief = (BriefBox.Text ?? string.Empty).Trim();
        string document = LocalOnlyText.ForPrompt(_documentItem, _documentMarkdown);
        string fromLibrary = AttachNamedDocuments(await Task.Run(
            FindNamedDocuments(string.Join("\n\n", _documentMarkdown, brief, ExamplesBox.Text)), cancellation));
        int sourceBudget = SessionWindowSupport.SourceBudget(settings);
        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            _documentTitle,
            document,
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            MemoryCheck.IsChecked == true,
            GuidanceCheck.IsChecked == true,
            webSearch,
            SearchQueriesBox.Text,
            WebProviderCombo.SelectedItem is WebSearchProviderKind webProviderKind
                ? webProviderKind
                : WebSearchProviderKind.Both,
            cancellation,
            memoryQueryText: _sources.CombinedSearchText(_documentTitle, _documentMarkdown + "\n\n" + brief),
            webSearchFallbackQuery: brief.Length == 0 ? _documentTitle : brief,
            packDocumentMarkdown: string.IsNullOrWhiteSpace(_documentMarkdown) ? (brief.Length == 0 ? "brief" : brief) : document,
            includeWebSearchWarnings: false,
            onStatus: status => StatusText.Text = status,
            sessionSourcesMarkdown: _sources.FormatSourcesMarkdown(sourceBudget),
            furtherReadingMarkdown: _sources.FormatFurtherReadingMarkdown(),
            memoryReach: ReachForArticle(sourceBudget));
        if (packed.WebHits is { Count: > 0 })
        {
            _sources.AddFurtherReading(packed.WebHits);
            packed = packed with { FurtherReadingMarkdown = _sources.FormatFurtherReadingMarkdown() };
        }

        RefreshSourceUi();
        StatusText.Text = (fromLibrary + " " + packed.StatusSummary).Trim();
        return new BlogPostService(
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
            factory: ClientFactoryForTests,
            pair: pair,
            sessionSourcesContext: packed.SessionSourcesMarkdown,
            furtherReadingContext: packed.FurtherReadingMarkdown,
            localCheckInstruction: LocalCheckInstruction,
            writingSamples: UseSamplesCheck.IsChecked == true
                ? VoiceProfileStore.FromSettings(settings).BuildSamplesPrompt(SelectedLanguage)
                : null);
    }

    private void ShowArticle(BlogPostService session, string text, bool editsDocument)
    {
        _session = session;
        _showSetup = false;
        _editsDocument = editsDocument;
        TranscriptPanel.Children.Clear();
        BuildCheckCards();
        ResetPoints(editsDocument);
        ResetNewVersion();
        ReplaceArticle(text);
        RefreshPoints();
        if (SetupPanel.Visibility == Visibility.Visible)
        {
            // The article and the discussion need the room. The button at the top left shows the panel again.
            SetupToggle_Click(this, new RoutedEventArgs());
        }

        KeepForRecovery();
    }

    /// <summary>One round at a time, with Stop, and with the window usable again whatever happens.</summary>
    private async Task RunBusyAsync(Func<CancellationToken, Task> round)
    {
        _busy = true;
        _cts = new CancellationTokenSource();
        SetBusyUi(true);
        try
        {
            await round(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Stopped. Your text did not change.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("BlogWindow", ex);
            StatusText.Text = ex.Message;
            if (IsVisible)
            {
                MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            _busy = false;
            _cts?.Dispose();
            _cts = null;
            SetBusyUi(false);
        }
    }

    private async void AskBoth_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: true);

    private async void AskA_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: true, askB: false);

    private async void AskB_Click(object sender, RoutedEventArgs e) =>
        await AskAsync(askA: false, askB: true);

    private void BackToArticle_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            _showSetup = false;
            SetBusyUi(false);
        }
    }

    /// <param name="question">A question from a button. The text that the person is typing then stays where it is.</param>
    internal async Task AskAsync(bool askA, bool askB, string? question = null)
    {
        if (_busy || _session is null)
        {
            return;
        }

        string message = (question ?? UserInput.Text ?? string.Empty).Trim();
        if (ResearchModeInfo.IsFollowUpEmpty(message))
        {
            StatusText.Text = ResearchModeInfo.EmptyFollowUpRefusal;
            return;
        }

        string selection = DraftBox.SelectedText;
        int selectionStart = DraftBox.SelectionStart;
        BlogPostService session = _session;
        await RunBusyAsync(async cancellation =>
        {
            session.SetDraft(DraftBox.Text);
            string fromLibrary = AttachNamedDocuments(await Task.Run(
                FindNamedDocuments(string.Join("\n\n", message, selection, _documentMarkdown, DraftBox.Text)), cancellation));
            if (MemoryCheck.IsChecked == true)
            {
                AppSettings settings = AppSettings.Load();
                string memory = await SessionWindowSupport.RefreshMemoryMarkdownAsync(
                    settings,
                    _sources.CombinedSearchText(_documentTitle, _documentMarkdown) + "\n\n" + message,
                    message,
                    includeMemory: true,
                    cancellation,
                    ReachForArticle(SourceBudgetAfterStart(settings)));
                session.UpdateAssistContext(memoryContext: memory);
            }
            else
            {
                session.UpdateAssistContext(memoryContext: string.Empty);
            }

            PushSourcesToSession();
            session.AddUserTurn(string.IsNullOrWhiteSpace(selection)
                ? message
                : $"{message}\n\n(About: \"{Shorten(selection, 200)}\")");
            AppendTurn(session.Turns[^1]);
            if (question is null)
            {
                UserInput.Clear();
            }

            int changes = 0;
            if (askA)
            {
                StatusText.Text = $"{session.ModelALabel} is answering…";
                changes += ShowReply(await session.DiscussAsync(RedTeamSpeaker.ModelA, message, selection, cancellation), selection, selectionStart);
            }

            if (askB && session.HasSecondModel)
            {
                StatusText.Text = $"{session.ModelBLabel} is answering…";
                changes += ShowReply(await session.DiscussAsync(RedTeamSpeaker.ModelB, message, selection, cancellation), selection, selectionStart);
            }

            StatusText.Text = changes == 0
                ? "Answered. Your text did not change."
                : $"{changes} proposed {(changes == 1 ? "change" : "changes")}. Your text changes only when you accept one.";
            StatusText.Text = (StatusText.Text + " " + fromLibrary).Trim();
        });
    }

    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.HasDraft)
        {
            StatusText.Text = "There is no article yet.";
            return;
        }

        _openNotesTab(_session.BuildNotesMarkdown());
        _closeWithoutQuestion = true;
        DialogResult = true;
        Close();
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.HasDraft)
        {
            StatusText.Text = "There is no article yet.";
            return;
        }

        var dialog = new SaveToLibraryDialog(
            $"Blog draft: {_documentTitle}",
            _session.BuildNotesMarkdown(),
            LibraryItemKind.Blog,
            preferredProjectId: _documentItem?.ProjectId ??
                                _sources.Sources.Select(s => s.LibraryProjectId).FirstOrDefault(id => id is not null),
            derivedFromItemIds: InputItemIds(),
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
            if (PassageBar.Visibility == Visibility.Visible)
            {
                CloseQuestion();
                return;
            }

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

        if (!_closeWithoutQuestion && HasUnsavedArticle)
        {
            MessageBoxResult answer = CloseAnswerForTests ?? MessageBox.Show(
                this,
                "The article has changes that are not saved. Save it under Article drafts?",
                "Folio",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !SaveArticle()))
            {
                e.Cancel = true;
                return;
            }
        }

        if (_busy)
        {
            _cts?.Cancel();
        }
    }

    private void TryCloseWindow() => Close();

    internal void SetBusyForTests(bool busy)
    {
        _busy = busy;
        _cts = busy ? new CancellationTokenSource() : null;
        SetBusyUi(busy);
    }

    internal void AddSourceForTests(SessionSource source) => AddSources([source], null);
    internal CancellationTokenSource? TokenForTests => _cts;
    internal string BriefForTests => BriefBox.Text;
    internal void StopForTests() => Stop_Click(this, new RoutedEventArgs());
    internal void CloseForTests() => Close_Click(this, new RoutedEventArgs());

    private void SetBusyUi(bool busy)
    {
        bool setup = !busy && InSetup;
        bool modelsReady = ModelPairUi.OptionalPairProblem(AppSettings.Load(), SelectedPair()) is null;
        StartButton.IsEnabled = !busy && (modelsReady || !InSetup);
        BackToArticleButton.IsEnabled = !busy;
        EditDocumentButton.IsEnabled = setup;
        PrimaryModelCombo.IsEnabled = !busy;
        PartnerModelCombo.IsEnabled = !busy;
        LibraryButton.IsEnabled = !busy;
        SavedNoteButton.IsEnabled = setup;
        AddFileButton.IsEnabled = !busy;
        AddUrlButton.IsEnabled = !busy;
        AddTextButton.IsEnabled = !busy;
        SearchMemoryButton.IsEnabled = !busy;
        SearchLinksButton.IsEnabled = !busy;
        RemoveSourceButton.IsEnabled = !busy;
        RemoveFurtherReadingButton.IsEnabled = !busy;
        SaveSourcesToMemoryCheck.IsEnabled = !busy;
        LanguageCombo.IsEnabled = setup;
        BriefBox.IsEnabled = setup;
        ExamplesBox.IsEnabled = setup;
        VoiceBox.IsEnabled = setup;
        GuidanceCheck.IsEnabled = setup;
        MemoryCheck.IsEnabled = !busy;
        WebSearchCheck.IsEnabled = setup;
        WebProviderCombo.IsEnabled = setup && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = setup && WebSearchCheck.IsChecked == true;
        bool working = _session is { HasDraft: true };
        bool second = SelectedPair().IsDistinct;
        AskAButton.IsEnabled = !busy && modelsReady && _session is not null;
        AskBButton.IsEnabled = AskAButton.IsEnabled && second;
        AskBothButton.IsEnabled = AskBButton.IsEnabled;
        AskAButton.Content = second ? "Ask writer" : "Ask";
        AskBButton.Visibility = second ? Visibility.Visible : Visibility.Collapsed;
        AskBothButton.Visibility = AskBButton.Visibility;
        NotesButton.IsEnabled = !busy && working;
        ReadAloudButton.IsEnabled = NotesButton.IsEnabled;
        SaveArticleButton.IsEnabled = NotesButton.IsEnabled;
        SaveLibraryButton.IsEnabled = NotesButton.IsEnabled;
        UserInput.IsEnabled = !busy && _session is not null;
        CheckAllButton.IsEnabled = !busy && working && modelsReady;
        RefreshCheckCards();
        NewVersionButton.IsEnabled = !busy && working;
        RefreshVersionPlan();
        RefreshPoints();
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshPasteUi();
        Cursor = null;
    }
}
