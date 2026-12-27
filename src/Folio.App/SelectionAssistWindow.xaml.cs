using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App;

/// <summary>
/// Edit, research, or red-team a selected passage with Model A or Model B.
/// Opening the window starts nothing; the human starts every round and must accept a draft.
/// </summary>
public partial class SelectionAssistWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SelectionAssistService _service;
    private readonly string _original;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _uiReady;
    private string? _webMarkdown;
    private string? _webKey;
    private string _bookNote = string.Empty;

    /// <summary>The accepted replacement text. Set only when DialogResult is true.</summary>
    public string? ResultText { get; private set; }

    public SelectionAssistWindow(
        string documentTitle,
        string documentMarkdown,
        int selectionStart,
        int selectionLength,
        SelectionAssistAction initialAction,
        Science.ScienceCheckReport? localCheck = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);

        _settings = AppSettings.Load();
        string guidance = string.Empty;
        try
        {
            guidance = GlobalGuidanceStore.FromSettings(_settings).LoadMoralPromptMarkdown();
        }
        catch
        {
            // Guidance is best effort; the service still refuses to invent sources.
        }

        _service = new SelectionAssistService(
            _settings,
            documentTitle,
            documentMarkdown,
            selectionStart,
            selectionLength,
            guidance,
            localCheckMarkdown: localCheck?.ToMarkdown());
        _original = _service.Selection;

        Title = $"Edit selection with AI · {documentTitle}";
        OriginalBox.Text = _original;
        ModelARadio.Content = "Model " + _service.ModelLabel(RedTeamSpeaker.ModelA);
        ModelBRadio.Content = "Model " + _service.ModelLabel(RedTeamSpeaker.ModelB);
        ModelCRadio.Content = "Model " + _service.ModelLabel(RedTeamSpeaker.ModelC);
        ModelCRadio.Visibility = _settings.ModelCEnabled ? Visibility.Visible : Visibility.Collapsed;

        InitModelChoice();
        InitWebProviderCombo();
        SearchQueriesBox.Text = string.Join(
            Environment.NewLine,
            SelectionAssistService.SuggestQueries(_original));
        if (localCheck is { OpenClaims.Count: > 0 })
        {
            InstructionBox.Text = SelectionAssistService.UncheckedClaimsQuestion(localCheck.OpenClaims);
            SearchQueriesBox.Text = string.Join(
                Environment.NewLine,
                SelectionAssistService.SuggestQueries(
                    string.Join(' ', localCheck.OpenClaims.Select(c => c.TrimEnd('.', ' ') + "."))));
        }

        _uiReady = true;

        switch (initialAction)
        {
            case SelectionAssistAction.Research:
                ResultTabs.SelectedItem = ResearchTab;
                WebSearchCheck.IsChecked = true;
                StatusText.Text =
                    "Press Research to check this selection. Web search is on; edit the queries first if you like.";
                if (localCheck is not null)
                {
                    StatusText.Text =
                        "The claims that were not checked locally are listed above, and the report goes along. " +
                        "Press Research to start. Web search is on; untick it if you do not want that.";
                }

                Loaded += (_, _) => ResearchButton.Focus();
                break;
            case SelectionAssistAction.RedTeam:
                ResultTabs.SelectedItem = RedTeamTab;
                StatusText.Text = "Press Red-team to attack the selection. Add a focus above if you want one.";
                Loaded += (_, _) => RedTeamButton.Focus();
                break;
            default:
                StatusText.Text =
                    "Describe the change, then press Rewrite. You get a draft to review; nothing changes until you accept.";
                Loaded += (_, _) => InstructionBox.Focus();
                break;
        }

        RefreshButtons();
    }

    private RedTeamSpeaker SelectedModel =>
        ModelCRadio.IsChecked == true
            ? RedTeamSpeaker.ModelC
            : ModelBRadio.IsChecked == true
                ? RedTeamSpeaker.ModelB
                : RedTeamSpeaker.ModelA;

    private void InitModelChoice()
    {
        bool a = _settings.CanUseModelA();
        bool b = _settings.CanUseModelB();
        bool c = _settings.CanUseModelC();
        ModelARadio.IsEnabled = a;
        ModelBRadio.IsEnabled = b;
        ModelCRadio.IsEnabled = c;
        if (!a && b)
        {
            ModelBRadio.IsChecked = true;
        }
        else if (!a && !b && c)
        {
            ModelCRadio.IsChecked = true;
        }

        if (!a && !b && !c)
        {
            StatusText.Text = "Make Model A, Model B, or Model C ready under Edit → Settings…";
        }
    }

    private void InitWebProviderCombo()
    {
        WebProviderCombo.Items.Clear();
        WebProviderCombo.Items.Add(WebSearchProviderKind.Both);
        WebProviderCombo.Items.Add(WebSearchProviderKind.Articles);
        WebProviderCombo.Items.Add(WebSearchProviderKind.Books);
        WebProviderCombo.Items.Add(WebSearchProviderKind.Tavily);
        WebProviderCombo.Items.Add(WebSearchProviderKind.Brave);

        WebProviderCombo.ToolTip = SessionWindowSupport.SearchProviderTip;
        ToolTipService.SetShowOnDisabled(WebProviderCombo, true);
        WebProviderCombo.SelectedItem = (_settings.HasTavilyKey(), _settings.HasBraveKey()) switch
        {
            (true, false) => WebSearchProviderKind.Tavily,
            (false, true) => WebSearchProviderKind.Brave,
            _ => WebSearchProviderKind.Both,
        };

        ProviderHintText.Text = _settings.HasTavilyKey() || _settings.HasBraveKey()
            ? "If a provider fails or returns nothing, Folio falls back to the other key, then DuckDuckGo and Wikipedia. Both also searches DOAJ and other article indexes. Articles searches those indexes only. Books reads passages from books and takes longer."
            : "No Tavily/Brave key set. Folio will search with DuckDuckGo, Wikipedia, and scholarly article indexes. Choose Articles for papers only, or Books for passages from books, which takes longer.";
    }

    private void Model_Changed(object sender, RoutedEventArgs e) => RefreshButtons();

    private void WebSearch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        bool on = WebSearchCheck.IsChecked == true;
        WebProviderCombo.IsEnabled = on && !_busy;
        SearchQueriesBox.IsEnabled = on && !_busy;
    }

    private void DraftBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        RefreshButtons();
    }

    private bool HasDraft =>
        !string.IsNullOrWhiteSpace(DraftBox.Text) &&
        !string.Equals(DraftBox.Text, _original, StringComparison.Ordinal);

    private void RefreshButtons()
    {
        if (!_uiReady)
        {
            return;
        }

        bool modelOk = SelectedModel switch
        {
            RedTeamSpeaker.ModelB => _settings.CanUseModelB(),
            RedTeamSpeaker.ModelC => _settings.CanUseModelC(),
            _ => _settings.CanUseModelA(),
        };

        RewriteButton.IsEnabled = !_busy && modelOk;
        ResearchButton.IsEnabled = !_busy && modelOk;
        RedTeamButton.IsEnabled = !_busy && modelOk;
        StopButton.IsEnabled = _busy;
        AcceptButton.IsEnabled = !_busy && HasDraft;
        AcceptButton.FontWeight = AcceptButton.IsEnabled ? FontWeights.SemiBold : FontWeights.Normal;
        BuildOnDraftCheck.IsEnabled = !_busy && HasDraft;
        if (!HasDraft)
        {
            BuildOnDraftCheck.IsChecked = false;
        }

        ModelARadio.IsEnabled = !_busy && _settings.CanUseModelA();
        ModelBRadio.IsEnabled = !_busy && _settings.CanUseModelB();
        ModelCRadio.IsEnabled = !_busy && _settings.CanUseModelC();
        InstructionBox.IsEnabled = !_busy;
        WebSearchCheck.IsEnabled = !_busy;
        WebProviderCombo.IsEnabled = !_busy && WebSearchCheck.IsChecked == true;
        SearchQueriesBox.IsEnabled = !_busy && WebSearchCheck.IsChecked == true;
        DraftBox.IsReadOnly = _busy;
        Cursor = _busy ? Cursors.Wait : null;
    }

    private async Task<string?> EnsureWebAsync(CancellationToken cancellationToken)
    {
        if (WebSearchCheck.IsChecked != true)
        {
            _bookNote = string.Empty;
            return null;
        }

        var queries = WebSearchService.ParseQueries(SearchQueriesBox.Text);
        if (queries.Count == 0)
        {
            queries = SelectionAssistService.SuggestQueries(_original, InstructionBox.Text);
        }

        var kind = WebProviderCombo.SelectedItem is WebSearchProviderKind k ? k : WebSearchProviderKind.Both;
        string key = kind + "|" + string.Join("\n", queries);
        if (key == _webKey && _webMarkdown is not null)
        {
            return _webMarkdown;
        }

        _bookNote = string.Empty;
        StatusText.Text = kind == WebSearchProviderKind.Books ? "Looking for books…" : "Searching the web…";
        var result = await new WebSearchService(_settings)
            .SearchWebOrBooksAsync(kind, queries, maxResultsPerQuery: 5, status => StatusText.Text = status, cancellationToken);

        // Without results, the next try searches again.
        _webKey = result.Hits.Count == 0 ? null : key;
        _webMarkdown = result.Hits.Count == 0 ? string.Empty : result.Markdown;
        _bookNote = kind == WebSearchProviderKind.Books ? " " + result.StatusSummary : string.Empty;
        WebBox.Text = _bookNote.TrimStart() + (_bookNote.Length == 0 ? string.Empty : Environment.NewLine + Environment.NewLine) + result.Markdown +
                      (result.Warnings.Count == 0
                          ? string.Empty
                          : Environment.NewLine + Environment.NewLine + "Notes:" + Environment.NewLine +
                            string.Join(Environment.NewLine, result.Warnings.Select(w => "- " + w)));
        StatusText.Text = result.StatusSummary;
        return string.IsNullOrWhiteSpace(_webMarkdown) ? null : _webMarkdown;
    }

    private async Task RunAsync(string busyText, Func<CancellationToken, Task> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _cts = new CancellationTokenSource();
        StatusText.Text = busyText;
        RefreshButtons();

        try
        {
            await work(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Stopped.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            _cts?.Dispose();
            _cts = null;
            RefreshButtons();
        }
    }

    private async void Rewrite_Click(object sender, RoutedEventArgs e)
    {
        string instruction = InstructionBox.Text.Trim();
        if (instruction.Length == 0)
        {
            StatusText.Text = "Say what should change before rewriting.";
            InstructionBox.Focus();
            return;
        }

        RedTeamSpeaker model = SelectedModel;
        await RunAsync($"{_service.ModelLabel(model)} is writing a draft…", async ct =>
        {
            string? web = await EnsureWebAsync(ct);
            string? research = UseResearchCheck.IsChecked == true ? ResearchBox.Text : null;
            string? redTeam = UseRedTeamCheck.IsChecked == true ? RedTeamBox.Text : null;
            string? previous = BuildOnDraftCheck.IsChecked == true && HasDraft ? DraftBox.Text : null;

            StatusText.Text = $"{_service.ModelLabel(model)} is writing a draft…";
            string draft = await _service.RewriteAsync(
                model, instruction, research, redTeam, previous, web, ct);

            DraftBox.Text = draft;
            DraftLabel.Text = $"Proposed draft (editable) · Model {_service.ModelLabel(model)}";
            ResultTabs.SelectedItem = DraftTab;

            var unlisted = _service.FindUnlistedUrls(draft, web);
            StatusText.Text = unlisted.Count == 0
                ? "Draft ready. Edit it if needed, then Accept, or refine and rewrite again."
                : "Draft ready, but it contains URL(s) that were not in your text or the search results. " +
                  "Check before accepting: " + string.Join(", ", unlisted.Take(3));
            StatusText.Text += _bookNote;
        });
    }

    private async void Research_Click(object sender, RoutedEventArgs e)
    {
        RedTeamSpeaker model = SelectedModel;
        await RunAsync($"{_service.ModelLabel(model)} is researching…", async ct =>
        {
            string? web = await EnsureWebAsync(ct);
            StatusText.Text = $"{_service.ModelLabel(model)} is researching…";
            string notes = await _service.ResearchAsync(model, InstructionBox.Text, web, ct);

            ResearchBox.Text = notes.Trim();
            UseResearchCheck.IsEnabled = true;
            UseResearchCheck.IsChecked = true;
            ResultTabs.SelectedItem = ResearchTab;
            StatusText.Text = web is null
                ? "Research done (no web results; treat outside claims as unverified). Tick the box on the Draft tab to use it in a rewrite."
                : "Research done. It is ticked for the next rewrite; untick it on the Draft tab if you do not want that.";
            StatusText.Text += _bookNote;
        });
    }

    private async void RedTeam_Click(object sender, RoutedEventArgs e)
    {
        RedTeamSpeaker model = SelectedModel;
        bool reviewDraft = HasDraft;
        string target = reviewDraft ? DraftBox.Text : _original;

        await RunAsync(
            $"{_service.ModelLabel(model)} is red-teaming the {(reviewDraft ? "draft" : "original selection")}…",
            async ct =>
            {
                string? web = await EnsureWebAsync(ct);
                StatusText.Text =
                    $"{_service.ModelLabel(model)} is red-teaming the {(reviewDraft ? "draft" : "original selection")}…";
                string notes = await _service.RedTeamAsync(model, target, InstructionBox.Text, web, ct);

                RedTeamBox.Text = notes.Trim();
                UseRedTeamCheck.IsEnabled = true;
                UseRedTeamCheck.IsChecked = true;
                ResultTabs.SelectedItem = RedTeamTab;
                StatusText.Text = reviewDraft
                    ? "Critique of the draft is ready. It is ticked for the next rewrite."
                    : "Critique of the original is ready. It is ticked for the next rewrite.";
                StatusText.Text += _bookNote;
            });
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (!HasDraft)
        {
            return;
        }

        ResultText = DraftBox.Text;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _cts?.Cancel();
            StatusText.Text = "Stopping…";
            return;
        }

        DialogResult = false;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _cts?.Cancel();
        base.OnClosing(e);
    }
}
