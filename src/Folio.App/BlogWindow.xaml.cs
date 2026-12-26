using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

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

    public BlogWindow(
        string documentTitle,
        string documentMarkdown,
        Action<string> openNotesTab,
        string? initialBrief = null)
    {
        InitializeComponent();
        _uiReady = true;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _openNotesTab = openNotesTab;

        LanguageCombo.Items.Add("Nederlands");
        LanguageCombo.Items.Add("English");
        LanguageCombo.SelectedIndex = 0;
        VoiceBox.Text = BlogVoice.DefaultProfile("nl");
        if (!string.IsNullOrWhiteSpace(initialBrief))
        {
            BriefBox.Text = initialBrief.Trim();
        }

        SearchQueriesBox.Text = _documentTitle;
        InitWebProviderCombo();
        InitModelPairCombos();
        RefreshHeader();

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
        HeaderText.Text =
            $"Document: {_documentTitle}\n" +
            ModelPairUi.HeaderLine(settings, SelectedPair());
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

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _session is not null)
        {
            return;
        }

        VoiceBox.Text = BlogVoice.DefaultProfile(SelectedLanguage);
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
                memoryQueryText: _documentTitle + "\n\n" + _documentMarkdown + "\n\n" + (BriefBox.Text ?? string.Empty),
                webSearchFallbackQuery: string.IsNullOrWhiteSpace(BriefBox.Text) ? _documentTitle : BriefBox.Text.Trim(),
                packDocumentMarkdown: string.IsNullOrWhiteSpace(_documentMarkdown) ? (BriefBox.Text ?? "brief") : _documentMarkdown,
                includeWebSearchWarnings: false,
                onStatus: status => StatusText.Text = status);
            _session = new BlogPostService(
                settings,
                _documentTitle,
                _documentMarkdown,
                brief,
                ExamplesBox.Text,
                VoiceBox.Text,
                SelectedLanguage,
                packed.LibraryMarkdown,
                packed.WebSearchMarkdown,
                packed.MemoryMarkdown,
                packed.GuidanceMarkdown,
                pair: pair);

            StatusText.Text = packed.StatusSummary + " Model A writing the draft…";
            AppendTurn(await _session.RunPrimaryDraftAsync(_cts.Token));

            StatusText.Text = "Model B checking sources, introductions, and tone…";
            AppendTurn(await _session.RunVerificationPassAsync(_cts.Token));

            StatusText.Text = "Draft round done. Ask follow-ups below. Nothing is published.";
            UserInput.IsEnabled = true;
            AskBothButton.IsEnabled = true;
            AskAButton.IsEnabled = true;
            AskBButton.IsEnabled = true;
            NotesButton.IsEnabled = _session.OpeningRoundComplete;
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
            createdBy: LibraryCreatedBy.Blog)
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
        SavedNoteButton.IsEnabled = !busy && _session is null;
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
        SaveLibraryButton.IsEnabled = !busy && _session is not null && _session.OpeningRoundComplete;
        UserInput.IsEnabled = !busy && _session is not null;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }
}
