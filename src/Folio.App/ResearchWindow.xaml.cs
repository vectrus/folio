using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;
using Folio.App.Theme;

namespace Folio.App;

/// <summary>Notes that Research puts in a tab: the session they came from, and whether that session is saved.</summary>
public sealed record OpenedNotes(string OriginId, bool SavedInLibrary);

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
    private readonly SessionSourceBag _sources = new();
    private string _priorNotes = string.Empty;
    private string? _continueNotesItemId;
    private bool _uiReady;
    private bool _suppressPairEvents;
    private bool _suppressResultEvents;
    private readonly string _originId = ResearchOriginStore.NewId();
    private LibraryItemRef? _continuedDocument;
    private bool _continued;

    internal void SetBusyForTests(bool busy)
    {
        _busy = busy;
        _cts = busy ? new CancellationTokenSource() : null;
        SetBusyUi(busy);
    }

    internal bool IsBusyForTests => _busy;
    internal CancellationTokenSource? TokenForTests => _cts;
    internal System.Windows.Controls.Button StartButtonForTests => StartButton;
    internal string StatusTextForTests => StatusText.Text;
    internal void StopForTests() => Stop_Click(this, new RoutedEventArgs());
    internal void CloseForTests() => Close_Click(this, new RoutedEventArgs());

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
        FolioTheme.Apply(this);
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
        RefreshSourceUi();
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
        RefreshPasteUi();
        TryAttachOpenedLibraryDocument();
    }

    public void TryAttachOpenedLibraryDocument()
    {
        if (_session is not null)
        {
            return;
        }

        try
        {
            var load = ResearchDossierStore.TryLoadForOpenDocument(
                LibraryStore.FromSettings(),
                _documentTitle,
                _documentMarkdown);
            if (load is null)
            {
                return;
            }

            if (load.DiffersFromLibrary)
            {
                StatusText.Text =
                    "The library has saved research with this title, made with another version of the text. " +
                    "This session uses the text in your tab. Choose Continue to add the saved notes and sources.";
                return;
            }

            PrefillContinue(load);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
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

    public void PrefillContinue(ResearchDossierLoad load)
    {
        ArgumentNullException.ThrowIfNull(load);
        _documentTitle = load.DocumentTitle;
        _documentMarkdown = load.DocumentMarkdown;
        _priorNotes = load.PriorNotes ?? string.Empty;
        _continueNotesItemId = load.Dossier.NotesItemId;
        _continued = true;
        _continuedDocument = string.IsNullOrWhiteSpace(load.Dossier.OriginalItemId)
            ? null
            : new LibraryItemRef(load.Dossier.ProjectId, load.Dossier.OriginalItemId);
        PrefillLibraryAttach(load.Dossier.ProjectId, load.Dossier.SourceItemIds);
        PrefillDerivedFrom(load.Dossier.SourceItemIds);
        PrefillAttachedNotes(_priorNotes, load.Dossier.SourceItemIds);
        AttachedNotesPanel.Visibility = string.IsNullOrWhiteSpace(_priorNotes)
            ? AttachedNotesPanel.Visibility
            : Visibility.Visible;
        foreach (var source in load.Sources)
        {
            _sources.TryAdd(source);
        }

        _sources.AddFurtherReading(load.FurtherReading);
        SearchQueriesBox.Text = _documentTitle;
        RefreshHeader();
        RefreshSourceUi();
        ResolveSkillPreview();
        StatusText.Text = string.IsNullOrWhiteSpace(_priorNotes)
            ? "Saved sources restored. Start a round to continue this research."
            : "Prior research restored with its files. Ask a follow-up to continue, or expand with a new round. Save updates the existing notes.";
        TryRestoreContinuedSession();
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
        SessionHeader.Show(HeaderText, _documentTitle, ModelPairUi.HeaderLine(settings, SelectedPair()));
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

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null)
        {
            MessageBox.Show(this, "Continue a saved research session before a new round starts.",
                "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var current = ResearchDossierStore.TryLoadForOpenDocument(
                LibraryStore.FromSettings(),
                _documentTitle,
                _documentMarkdown);
            if (current is not null)
            {
                PrefillContinue(current);
                return;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }

        var dialog = new ContinueResearchDialog(_documentTitle) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedLoad is null)
        {
            return;
        }

        PrefillContinue(dialog.SelectedLoad);
    }

    private async void TryRestoreContinuedSession()
    {
        if (string.IsNullOrWhiteSpace(_priorNotes) || _session is not null)
        {
            return;
        }

        try
        {
            var settings = AppSettings.Load();
            int budget = Math.Max(2_000, settings.ClampMaxInputCharacters() / 3);
            var assist = await Task.Run(() => SessionAssistContext.Build(
                settings,
                _documentMarkdown,
                _sources.CombinedSearchText(_documentTitle, _documentMarkdown),
                _attachLibrary,
                _attachProjectId,
                _attachItemIds,
                MemoryCheck.IsChecked == true,
                GuidanceCheck.IsChecked == true,
                webSearchEnabled: false));
            _session = new ResearchService(
                settings,
                _documentTitle,
                _documentMarkdown,
                libraryContext: assist.LibraryMarkdown,
                webSearchContext: null,
                memoryContext: assist.MemoryMarkdown,
                guidanceContext: assist.GuidanceMarkdown,
                skill: _skill,
                mode: _mode,
                attachedNotes: _priorNotes,
                sourceItemIds: CombinedSourceIds(),
                pair: SelectedPair(),
                sessionSourcesContext: _sources.FormatSourcesMarkdown(budget),
                furtherReadingContext: _sources.FormatFurtherReadingMarkdown(),
                localCheckInstruction: LocalCheckInstruction,
                originId: _originId);
            _session.RestorePriorNotes(_priorNotes);
            TranscriptPanel.Children.Clear();
            foreach (var turn in _session.Turns)
            {
                AppendTurn(turn);
            }

            RefreshResultPanes();

            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = true;
            ArticleButton.IsEnabled = NotesButton.IsEnabled && WriteArticle is not null;
            SaveLibraryButton.IsEnabled = true;
            StartButton.Content = "Expand " + ResearchModeInfo.DisplayName(_mode).ToLowerInvariant() + " round";
            ContinueButton.IsEnabled = false;
            RefreshPasteUi();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void PersistSourcesToAttachedProject()
    {
        if (!_attachLibrary || string.IsNullOrWhiteSpace(_attachProjectId))
        {
            return;
        }

        try
        {
            var store = LibraryStore.FromSettings();
            var project = store.GetProject(_attachProjectId);
            if (project is null)
            {
                return;
            }

            foreach (var source in _sources.Sources)
            {
                if (source.Kind == SessionSourceKind.LocalCheck)
                {
                    // A check goes to the library only when the person saves the research.
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(source.LibraryItemId) &&
                    (string.Equals(source.LibraryProjectId, _attachProjectId, StringComparison.OrdinalIgnoreCase) ||
                     ResearchDossierStore.StaysInOwnProject(store, source, _attachProjectId)))
                {
                    // Text from a private project never moves to another project.
                    continue;
                }

                string? hint = source.Hint ?? source.Url;
                var existing = project.Items.FirstOrDefault(i =>
                    !string.IsNullOrWhiteSpace(hint) &&
                    string.Equals(i.SourceHint, hint, StringComparison.OrdinalIgnoreCase));
                string itemId = existing?.Id ?? store.AddMarkdownItem(
                    _attachProjectId,
                    source.Title,
                    source.Markdown,
                    LibraryItemKind.Source,
                    sourceHint: hint,
                    createdBy: LibraryCreatedBy.Research).Id;
                if (!_sourceItemIds.Contains(itemId, StringComparer.OrdinalIgnoreCase))
                {
                    _sourceItemIds.Add(itemId);
                }
            }
        }
        catch
        {
            // Session attach still works if the project copy fails.
        }
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var picked = SessionWindowSupport.PickLibrarySources(this, _attachProjectId);
        if (picked.Count > 0)
        {
            AddSources(picked, $"Added {picked.Count} library document(s) as sources.");
        }
    }

    /// <summary>Changes the project that came along with "Continue research" in the library.</summary>
    private void AttachedProject_Click(object sender, RoutedEventArgs e)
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

        AttachedProjectMenuItem.Visibility =
            _attachLibrary && _session is null ? Visibility.Visible : Visibility.Collapsed;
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

        if (_sources.Sources.Count > 0)
        {
            parts.Add($"Sources: {_sources.Sources.Count}");
        }

        if (_sources.FurtherReading.Count > 0)
        {
            parts.Add($"Further reading: {_sources.FurtherReading.Count}");
        }

        if (WebSearchCheck.IsChecked == true)
        {
            parts.Add($"Web: {WebProviderCombo.SelectedItem}");
        }

        ContextStatusText.Text = string.Join(" · ", parts);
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
        BeforeRoundPanel.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        PasteContextPanel.Visibility = showPaste ? Visibility.Visible : Visibility.Collapsed;
        TranscriptHost.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        UserInput.Visibility = showPaste ? Visibility.Collapsed : Visibility.Visible;
        StartButton.Style = (Style)FindResource(showPaste ? "FolioPrimaryButton" : "FolioQuietButton");
        AskBothButton.Style = (Style)FindResource(showPaste ? "FolioStandardButton" : "FolioPrimaryButton");
        ModelAEmptyHint.Visibility = string.IsNullOrWhiteSpace(ModelAResultBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ModelBEmptyHint.Visibility = string.IsNullOrWhiteSpace(ModelBResultBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        PasteContextBox.IsEnabled = showPaste && !_busy;
        AddPasteContextButton.IsEnabled = showPaste && !_busy;
        RefreshResultUi();
    }

    private void RefreshResultUi()
    {
        bool canEdit = !_busy && _session is not null;
        ModelAResultBox.IsReadOnly = !canEdit;
        ModelBResultBox.IsReadOnly = !canEdit;
        AddModelASelectionButton.IsEnabled = canEdit;
        AddModelBSelectionButton.IsEnabled = canEdit;
        CheckModelASelectionButton.IsEnabled = canEdit;
        CheckModelBSelectionButton.IsEnabled = canEdit;
        if (_session is null)
        {
            ModelAResultHeader.Text = "Model A result";
            ModelBResultHeader.Text = "Model B result";
            if (!_suppressResultEvents)
            {
                ClearResultPanes();
            }
        }
        else
        {
            ModelAResultHeader.Text = "Model A · " + _session.ModelALabel;
            ModelBResultHeader.Text = "Model B · " + _session.ModelBLabel;
        }
    }

    private void ClearResultPanes()
    {
        _suppressResultEvents = true;
        ModelAResultBox.Text = string.Empty;
        ModelBResultBox.Text = string.Empty;
        _suppressResultEvents = false;
    }

    private void RefreshResultPanes()
    {
        if (_session is null)
        {
            ClearResultPanes();
            RefreshResultUi();
            return;
        }

        _suppressResultEvents = true;
        ModelAResultBox.Text = _session.WorkingResultText(RedTeamSpeaker.ModelA);
        ModelBResultBox.Text = _session.WorkingResultText(RedTeamSpeaker.ModelB);
        _suppressResultEvents = false;
        RefreshResultUi();
    }

    private void FlushResultEdits()
    {
        if (_session is null || _suppressResultEvents)
        {
            return;
        }

        _session.ApplyHumanResultEdits(ModelAResultBox.Text, ModelBResultBox.Text);
    }

    private void AddModelASelection_Click(object sender, RoutedEventArgs e) =>
        AddResultSelectionToChat(ModelAResultBox, "Model A");

    private void AddModelBSelection_Click(object sender, RoutedEventArgs e) =>
        AddResultSelectionToChat(ModelBResultBox, "Model B");

    private void CheckModelASelection_Click(object sender, RoutedEventArgs e) =>
        ShowScienceCheck(ResultScienceRequest(ModelAResultBox, "Model A"));

    private void CheckModelBSelection_Click(object sender, RoutedEventArgs e) =>
        ShowScienceCheck(ResultScienceRequest(ModelBResultBox, "Model B"));

    internal ScienceCheckRequest? ResultScienceRequest(TextBox source, string which) =>
        ScienceRequest(source.SelectedText, $"Selection in the {which} result", $"Select part of the {which} result first.");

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
            OpenNotes = _openNotesTab,
            AddAsSource = report => AddSources(
                [LocalCheckSource.From(report)],
                "Added the local science check to this session. Nothing was started."),
        };
    }

    private void AddResultSelectionToChat(TextBox source, string which)
    {
        string selected = source.SelectedText ?? string.Empty;
        if (string.IsNullOrWhiteSpace(selected))
        {
            StatusText.Text = $"Select part of the {which} result first.";
            return;
        }

        if (_session is null || !UserInput.IsEnabled)
        {
            StatusText.Text = "Start a research round before adding a selection to the chat.";
            return;
        }

        string snippet = selected.Trim();
        if (string.IsNullOrWhiteSpace(UserInput.Text))
        {
            UserInput.Text = snippet;
        }
        else
        {
            UserInput.Text = UserInput.Text.TrimEnd() + Environment.NewLine + Environment.NewLine + snippet;
        }

        UserInput.CaretIndex = UserInput.Text.Length;
        UserInput.Focus();
        StatusText.Text = $"Added the selected {which} passage to the chat.";
    }

    private void SearchMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new MemorySearchDialog(_documentTitle, pickForSession: true) { Owner = this };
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
            string.IsNullOrWhiteSpace(SearchQueriesBox.Text) ? _documentTitle : SearchQueriesBox.Text,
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
        if (_session is null)
        {
            ResolveSkillPreview();
        }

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
        int added = 0;
        List<SessionSource> asked = sources.ToList();
        foreach (var source in asked)
        {
            if (_sources.TryAdd(source))
            {
                added++;
                if (!string.IsNullOrWhiteSpace(source.LibraryItemId) &&
                    !_sourceItemIds.Contains(source.LibraryItemId, StringComparer.OrdinalIgnoreCase))
                {
                    _sourceItemIds.Add(source.LibraryItemId);
                }
            }
        }

        RefreshSourceUi();
        PersistSourcesToAttachedProject();
        PushSourcesToSession();
        if (_session is null)
        {
            ResolveSkillPreview();
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            StatusText.Text = SessionWindowSupport.AddedStatus(status, asked.Count, added, _sources);
        }
    }

    private void RefreshSourceUi()
    {
        SessionWindowSupport.RefreshSourceList(SourceList, _sources);
        SessionWindowSupport.RefreshFurtherReadingList(FurtherReadingList, _sources);
        PreferLocalCheck.Visibility = LocalCheckSource.IsAttached(_sources) ? Visibility.Visible : Visibility.Collapsed;
        UpdateContextStatus();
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

    private IReadOnlyList<string> MemoryTerms()
    {
        if (MemoryCheck.IsChecked != true)
        {
            return Array.Empty<string>();
        }

        return FolioSkillRouter.CollectMemoryTerms(_sources.CombinedSearchText(_documentTitle, _documentMarkdown));
    }

    private void ResolveSkillPreview()
    {
        try
        {
            var service = new FolioSkillService(AppSettings.Load());
            var route = service.Preview(
                _documentTitle,
                _sources.CombinedSearchText(_documentTitle, _documentMarkdown),
                MemoryTerms());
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
            _sources.CombinedSearchText(_documentTitle, _documentMarkdown),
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
            _sources.CombinedSearchText(_documentTitle, _documentMarkdown),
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

    private readonly string _recoveryId = Guid.NewGuid().ToString("N");

    /// <summary>A round costs time and money, so its text survives a crash until this window closes.</summary>
    private void KeepForRecovery()
    {
        if (_session is not null)
        {
            RecoveryStore.Keep(_recoveryId, "Research: " + _documentTitle, null, _session.BuildNotesMarkdown());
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
        bool modelTurn = turn.Speaker is RedTeamSpeaker.ModelA or RedTeamSpeaker.ModelB;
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
            Margin = new Thickness(0, 0, 0, modelTurn ? 0 : 6),
        });
        if (modelTurn)
        {
            stack.Children.Add(new TextBlock
            {
                Text = turn.Speaker == RedTeamSpeaker.ModelA
                    ? "Result is in the Model A pane on the right."
                    : "Result is in the Model B pane on the right.",
                Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            });
        }
        else
        {
            stack.Children.Add(new TextBox
            {
                Text = turn.Text,
                TextWrapping = TextWrapping.Wrap,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
            });
        }

        block.Child = stack;
        TranscriptPanel.Children.Add(block);
        TranscriptScroll.ScrollToEnd();
        if (modelTurn)
        {
            RefreshResultPanes();
        }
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
        ClearResultPanes();

        try
        {
            string brief = (ConstraintBriefBox.Text ?? string.Empty).Trim();
            string attached = (AttachedNotesBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(attached))
            {
                attached = _priorNotes;
            }
            string? refuse = ResearchService.RefuseIfCannotStart(_mode, _documentMarkdown, brief);
            if (refuse is not null)
            {
                StatusText.Text = refuse;
                MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ConsumePasteContext();

            if (!await EnsureSkillBeforeRoundAsync(settings, _cts.Token))
            {
                return;
            }

            int sourceBudget = Math.Max(2_000, settings.ClampMaxInputCharacters() / 3);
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
                memoryQueryText: _sources.CombinedSearchText(_documentTitle, _documentMarkdown),
                onStatus: status => StatusText.Text = status,
                sessionSourcesMarkdown: _sources.FormatSourcesMarkdown(sourceBudget),
                furtherReadingMarkdown: _sources.FormatFurtherReadingMarkdown());
            if (packed.WebHits is { Count: > 0 })
            {
                _sources.AddFurtherReading(packed.WebHits);
                packed = packed with { FurtherReadingMarkdown = _sources.FormatFurtherReadingMarkdown() };
            }

            RefreshSourceUi();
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
                pair: pair,
                sessionSourcesContext: packed.SessionSourcesMarkdown,
                furtherReadingContext: packed.FurtherReadingMarkdown,
                localCheckInstruction: LocalCheckInstruction,
                originId: _originId);

            StatusText.Text = packed.StatusSummary + " Model A researching…";
            AppendTurn(await _session.RunPrimaryResearchAsync(_cts.Token));

            StatusText.Text = "Model B verifying…";
            AppendTurn(await _session.RunVerificationPassAsync(_cts.Token));

            StatusText.Text = $"{ResearchModeInfo.DisplayName(_mode)} round done. Edit Model A or Model B on the right, or ask a follow-up below.";
            RefreshPasteUi();
            RefreshResultPanes();
            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = _session.OpeningRoundComplete;
            ArticleButton.IsEnabled = NotesButton.IsEnabled && WriteArticle is not null;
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
            if (_session is not null)
            {
                RefreshResultPanes();
            }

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
            FlushResultEdits();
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

            StatusText.Text = "Ready for another question. Edit the results on the right, or add a selected passage to the chat.";
            RefreshResultPanes();
            NotesButton.IsEnabled = true;
            ArticleButton.IsEnabled = NotesButton.IsEnabled && WriteArticle is not null;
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

        FlushResultEdits();
        KeepOrigin();
        if (OpenNotesTab is null)
        {
            _openNotesTab(_session.BuildNotesMarkdown());
        }
        else
        {
            OpenNotesTab(_session.BuildNotesMarkdown(), new OpenedNotes(_originId, SavedInLibrary: _continueNotesItemId is not null));
        }

        DialogResult = true;
        Close();
    }

    /// <summary>Opens the notes in a tab that remembers this session. Without it, only the text is passed on.</summary>
    public Action<string, OpenedNotes>? OpenNotesTab { get; init; }

    /// <summary>The library item of the document in the tab, when it has one.</summary>
    public LibraryItemRef? DocumentItem { get; init; }

    /// <summary>
    /// Records the document, the sources, and the links under the id in the notes. Notes in a tab can then
    /// find them back, for example in Blog post.
    /// </summary>
    internal void KeepOrigin()
    {
        try
        {
            var store = LibraryStore.FromSettings();
            LibraryItemRef? documentItem = _continued ? _continuedDocument : DocumentItem;
            SessionSource? document = string.IsNullOrWhiteSpace(_documentMarkdown)
                ? null
                : new SessionSource(
                    _documentTitle,
                    documentItem is null ? SessionSourceKind.Text : SessionSourceKind.Library,
                    _documentMarkdown,
                    libraryProjectId: documentItem?.ProjectId,
                    libraryItemId: documentItem?.ItemId);
            var sources = _sources.Sources.ToList();
            var known = sources.Select(s => s.LibraryItemId)
                .Append(documentItem?.ItemId)
                .Append(_continueNotesItemId)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string id in UsedLibraryItemIds(store).Where(id => known.Add(id)))
            {
                if (LibraryItemSaver.Resolve(store, new LibraryItemRef(_attachProjectId ?? string.Empty, id)) is { } item)
                {
                    sources.Add(new SessionSource(
                        store.GetProject(item.ProjectId)!.Items.First(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)).Title,
                        SessionSourceKind.Library,
                        store.ReadItemMarkdown(item.ProjectId, item.ItemId),
                        libraryProjectId: item.ProjectId,
                        libraryItemId: item.ItemId));
                }
            }

            new ResearchOriginStore(store).Keep(
                _originId,
                document,
                sources.Where(s => _continueNotesItemId is null ||
                                   !string.Equals(s.LibraryItemId, _continueNotesItemId, StringComparison.OrdinalIgnoreCase)),
                _sources.FurtherReading);
        }
        catch (Exception ex)
        {
            // The notes themselves are worth more than their link to the sources.
            CrashLog.Write("ResearchWindow.KeepOrigin", ex);
        }
    }

    /// <summary>Chosen library items, and the items of an attached project when none were chosen.</summary>
    private IEnumerable<string> UsedLibraryItemIds(LibraryStore store) =>
        _attachLibrary && _attachItemIds.Count == 0 && _attachProjectId is not null
            ? CombinedSourceIds().Concat(LibraryContextBuilder.DefaultItems(store, _attachProjectId).Select(i => i.Id))
            : CombinedSourceIds();

    /// <summary>Opens Blog post with this input.</summary>
    public Action<ArticleInput, Window>? WriteArticle { get; init; }

    private void Article_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || WriteArticle is null)
        {
            return;
        }

        FlushResultEdits();
        var notes = new SessionSource(
            $"{ResearchModeInfo.DisplayName(_mode)}: {_documentTitle}",
            SessionSourceKind.Text,
            _session.BuildNotesMarkdown());
        var ids = CombinedSourceIds().ToList();
        if (_continueNotesItemId is not null)
        {
            ids.Add(_continueNotesItemId);
        }

        WriteArticle(
            new ArticleInput(_documentTitle, _documentMarkdown, [notes, .. _sources.Sources], _sources.FurtherReading, ids),
            this);
    }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.OpeningRoundComplete)
        {
            StatusText.Text = "Model B's pass is required before notes can be saved.";
            return;
        }

        FlushResultEdits();

        if (!string.IsNullOrWhiteSpace(_attachProjectId) &&
            !string.IsNullOrWhiteSpace(_continueNotesItemId))
        {
            try
            {
                var store = LibraryStore.FromSettings();
                var dossier = ResearchDossierStore.Save(
                    store,
                    _attachProjectId,
                    _documentTitle,
                    _documentMarkdown,
                    _session.BuildNotesMarkdown(),
                    _sources.Sources,
                    _sources.FurtherReading,
                    ResearchModeInfo.DisplayName(_mode),
                    notesItemId: _continueNotesItemId,
                    continuedFromItemId: _continuedDocument?.ItemId);
                _continueNotesItemId = dossier.NotesItemId;
                PersistSourcesToAttachedProject();
                KeepOriginForItem(store);
                var project = store.GetProject(_attachProjectId);
                StatusText.Text =
                    $"Updated the existing research notes in \"{project?.Name ?? "the saved project"}\": original document, used files, notes, and links.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            }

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

        if (dialog.ShowDialog() == true && dialog.SavedItem is not null &&
            !string.IsNullOrWhiteSpace(dialog.SavedProjectId))
        {
            try
            {
                var store = LibraryStore.FromSettings();
                var dossier = ResearchDossierStore.Save(
                    store,
                    dialog.SavedProjectId,
                    _documentTitle,
                    _documentMarkdown,
                    _session.BuildNotesMarkdown(),
                    _sources.Sources,
                    _sources.FurtherReading,
                    ResearchModeInfo.DisplayName(_mode),
                    notesItemId: dialog.SavedItem.Id);
                _continueNotesItemId = dossier.NotesItemId;
                _attachLibrary = true;
                _attachProjectId = dialog.SavedProjectId;
                PersistSourcesToAttachedProject();
                KeepOriginForItem(store);

                StatusText.Text =
                    $"Saved research dossier to \"{dialog.SavedProjectName}\": original document, used files, notes, and links.";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Notes saved, but the dossier could not keep every file together: {ex.Message}";
            }
        }
    }

    private void KeepOriginForItem(LibraryStore store)
    {
        KeepOrigin();
        if (_continueNotesItemId is not null)
        {
            new ResearchOriginStore(store).KeepForItem(_originId, _continueNotesItemId);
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

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_session is not null && e.NewSize.Width < 1180)
        {
            SetupPanel.Visibility = Visibility.Collapsed;
            SetupColumn.Width = new GridLength(0);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            TryCloseWindow();
        }

        if (e.Key == System.Windows.Input.Key.Delete && SourceList.IsKeyboardFocusWithin)
        {
            RemoveSource_Click(sender, e);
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

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy && (_session is not null || AppSettings.Load().CanUsePair(SelectedPair()));
        PrimaryModelCombo.IsEnabled = !busy && _session is null;
        PartnerModelCombo.IsEnabled = !busy && _session is null;
        ContinueButton.IsEnabled = !busy && _session is null;
        LibraryButton.IsEnabled = !busy;
        AddFileButton.IsEnabled = !busy;
        AddUrlButton.IsEnabled = !busy;
        AddTextButton.IsEnabled = !busy;
        SearchMemoryButton.IsEnabled = !busy;
        SearchLinksButton.IsEnabled = !busy;
        RemoveSourceButton.IsEnabled = !busy;
        RemoveFurtherReadingButton.IsEnabled = !busy;
        SaveSourcesToMemoryCheck.IsEnabled = !busy;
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
        ArticleButton.IsEnabled = NotesButton.IsEnabled && WriteArticle is not null;
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        UserInput.IsEnabled = !busy && _session is not null;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshPasteUi();
        RefreshResultUi();
        ConstraintBriefBox.IsEnabled = !busy && _session is null;
        AttachedNotesBox.IsEnabled = !busy && _session is null;
        AttachNotesButton.IsEnabled = !busy && _session is null;
        Cursor = null;
    }
}
