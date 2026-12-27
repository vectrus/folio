using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Voice;

namespace Folio.App;

/// <summary>
/// The article itself: the editor, the changes that a model proposes, and the four checks. Only typing and
/// Accept change the text.
/// </summary>
public partial class BlogWindow
{
    private readonly Dictionary<BlogCheckKind, CheckCard> _checkCards = [];
    private readonly DispatcherTimer _recoveryTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _showSetup;
    private bool _editsDocument;
    private bool _closeWithoutQuestion;
    private string? _savedArticle;

    /// <summary>Before the first draft, and again while a new draft is being prepared.</summary>
    private bool InSetup => _session is null || _showSetup;

    private bool HasUnsavedArticle =>
        _session?.BuildArticleMarkdown() is { } article &&
        (_savedArticle is null || !LibraryContentIdentity.SameContent(article, _savedArticle));

    internal static BlogPostService.AiClientFactory? ClientFactoryForTests { get; set; }
    internal static bool? ConfirmAnswerForTests { get; set; }
    internal static MessageBoxResult? CloseAnswerForTests { get; set; }
    internal BlogPostService? SessionForTests => _session;

    private bool Confirm(string question) =>
        ConfirmAnswerForTests ??
        MessageBox.Show(this, question, "Folio", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) ==
        MessageBoxResult.Yes;

    /// <summary>
    /// After a change of more than one character, WPF can keep drawing old lines, or draw a line twice. The text
    /// is right but the picture is not. Changing the wrapping makes the text box measure every line again.
    /// </summary>
    private void RedrawArticle()
    {
        DraftBox.TextWrapping = TextWrapping.NoWrap;
        DraftBox.TextWrapping = TextWrapping.Wrap;
    }

    private void DraftBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (e.Changes.Any(c => c.AddedLength > 1 || c.RemovedLength > 1))
        {
            RedrawArticle();
        }

        MovePlaces(e.Changes);
        if (_session is null)
        {
            return;
        }

        _session.SetDraft(DraftBox.Text);
        foreach (CheckCard card in _checkCards.Values)
        {
            card.RefreshAge(_session.Draft);
        }

        RefreshVersionAge();
        _recoveryTimer.Stop();
        _recoveryTimer.Start();
    }

    private void DraftBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        string selected = DraftBox.SelectedText;
        SelectionNote.Text = string.IsNullOrWhiteSpace(selected)
            ? string.Empty
            : $"Your question goes with the selected passage: \u201C{Shorten(selected, 90)}\u201D";
        RefreshNewPointPassage(chosen: !_selecting);
        SelectionNote.Visibility = SelectionNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaceSelected();
    }

    private void CheckDraftScience_Click(object sender, RoutedEventArgs e) =>
        ShowScienceCheck(string.IsNullOrWhiteSpace(DraftBox.SelectedText)
            ? ScienceRequest(DraftBox.Text, "The article", "The article is empty.")
            : DraftScienceRequest(DraftBox, "the author"));

    private static string Shorten(string text, int length)
    {
        string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= length ? line : line[..(length - 1)].TrimEnd() + "…";
    }

    // ---- Proposed changes ----

    /// <param name="selection">The passage that the question was about, with its place at that moment.</param>
    private int ShowReply(BlogReply reply, string selection = "", int selectionStart = 0)
    {
        AppendTurn(reply.Turn);
        foreach (BlogChange change in reply.Changes)
        {
            if (selection.IndexOf(change.Old, StringComparison.Ordinal) is >= 0 and var within &&
                StandsAt(change.Old, selectionStart + within))
            {
                RememberPlace(change, selectionStart + within);
            }

            TranscriptPanel.Children.Add(ChangeCard(change));
        }

        TranscriptScroll.ScrollToEnd();
        return reply.Changes.Count;
    }

    /// <summary>
    /// Puts one accepted change in the article. Null when done. Otherwise Folio asks something above the
    /// article, and this is what the card says meanwhile. It goes through the text box, so Ctrl+Z undoes it.
    /// </summary>
    /// <param name="done">Gets the number of places that changed; 0 when the person changed nothing.</param>
    internal string? Accept(BlogChange change, Action<int>? done = null) =>
        Place(change, change.Old, change.New, places =>
        {
            if (places > 0)
            {
                change.State = BlogChangeState.Accepted;
                SettlePoint(change);
                KeepForRecovery();
            }

            done?.Invoke(places);
        });

    private void SettlePoint(BlogChange change)
    {
        if (change.Point is not null && _session is { } session)
        {
            session.Settle(change);
            PointsChanged();
        }
    }

    /// <param name="used">Runs when the change, or another version of it, is in the article.</param>
    private Border ChangeCard(BlogChange change, UIElement? note = null, Action? used = null)
    {
        var stack = new StackPanel();
        stack.Children.Add(Line(change.Why.Length > 0 ? "Proposed change: " + change.Why : "Proposed change", bold: true));
        stack.Children.Add(Label("Now"));
        stack.Children.Add(Quote(change.Old));
        TextBlock becomes = Label(change.New.Length == 0 ? "Remove this passage" : "Becomes");
        var proposed = new Decorator();
        if (change.New.Length > 0)
        {
            proposed.Child = Quote(change.New);
        }

        stack.Children.Add(becomes);
        stack.Children.Add(proposed);
        if (note is not null)
        {
            stack.Children.Add(note);
        }

        TextBlock result = Line(string.Empty);
        result.Visibility = Visibility.Collapsed;
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button accept = SmallButton("Accept", "FolioPrimaryButton");
        Button reject = SmallButton("Reject");
        Button show = SmallButton("Show in text");
        void Decided(string text)
        {
            result.Text = text;
            result.Visibility = Visibility.Visible;
        }

        accept.Click += (_, _) =>
        {
            string? question = Accept(change, places =>
            {
                Decided(places switch
                {
                    0 => NothingChanged,
                    1 => "Accepted. Ctrl+Z in the editor undoes it.",
                    _ => $"Accepted in {places} places. Ctrl+Z in the editor undoes it.",
                });
                if (places > 0)
                {
                    used?.Invoke();
                    accept.Visibility = reject.Visibility = Visibility.Collapsed;
                }
            });
            if (question is not null)
            {
                Decided(question);
            }
        };
        reject.Click += (_, _) =>
        {
            change.State = BlogChangeState.Rejected;
            Decided("Rejected. Your text stays as it is.");
            accept.Visibility = reject.Visibility = Visibility.Collapsed;
        };
        show.Click += (_, _) => ShowInArticle(change);
        var versions = new VersionList(this, change, problem =>
        {
            Decided(problem ?? UsedText);
            if (problem is null)
            {
                used?.Invoke();
                becomes.Text = "Became";
                proposed.Child = Quote(change.New);
                accept.Visibility = reject.Visibility = Visibility.Collapsed;
            }
        });
        buttons.Children.Add(accept);
        buttons.Children.Add(reject);
        buttons.Children.Add(show);
        buttons.Children.Add(versions.Button);
        stack.Children.Add(buttons);
        stack.Children.Add(result);
        stack.Children.Add(versions.Panel);
        return Card(stack);
    }

    // ---- Checks ----

    private void BuildCheckCards()
    {
        ChecksPanel.Children.Clear();
        _checkCards.Clear();
        _recoveryTimer.Tick -= RecoveryTimer_Tick;
        _recoveryTimer.Tick += RecoveryTimer_Tick;
        foreach (BlogCheckKind kind in Enum.GetValues<BlogCheckKind>())
        {
            var card = new CheckCard(this, kind);
            _checkCards[kind] = card;
            ChecksPanel.Children.Add(card.View);
        }
    }

    private void RecoveryTimer_Tick(object? sender, EventArgs e)
    {
        _recoveryTimer.Stop();
        KeepForRecovery();
        RefreshNewVersion();
        RefreshPoints();
    }

    private void RefreshCheckCards()
    {
        foreach (CheckCard card in _checkCards.Values)
        {
            card.Run.IsEnabled = !_busy && _session is { HasDraft: true };
        }
    }

    private async void CheckAll_Click(object sender, RoutedEventArgs e) =>
        await RunChecksAsync(Enum.GetValues<BlogCheckKind>());

    /// <summary>Each check reads the text of the moment that it starts.</summary>
    internal async Task RunChecksAsync(params BlogCheckKind[] kinds)
    {
        if (_busy || _session is not { HasDraft: true } session)
        {
            return;
        }

        await RunBusyAsync(async cancellation =>
        {
            foreach (BlogCheckKind kind in kinds)
            {
                session.SetDraft(DraftBox.Text);
                PushSourcesToSession();
                StatusText.Text = $"Checking: {BlogPostService.CheckName(kind)}…";
                BlogCheckBasis basis = await BuildBasisAsync(kind, session.Draft!, cancellation);
                if (!basis.IsEmpty && ModelPairUi.OptionalPairProblem(AppSettings.Load(), SelectedPair()) is { } problem &&
                    ClientFactoryForTests is null)
                {
                    throw new InvalidOperationException(problem);
                }

                BlogCheckReport report = await session.RunCheckAsync(kind, basis, cancellation);
                _checkCards[kind].Show(report);
                _checkCards[kind].RefreshAge(session.Draft);
                KeepForRecovery();
            }

            PointsChanged();
            StatusText.Text = "Checked. Your text did not change. Edit it and check again when you want.";
        });
    }

    private async Task<BlogCheckBasis> BuildBasisAsync(BlogCheckKind kind, string draft, CancellationToken cancellation)
    {
        AppSettings settings = AppSettings.Load();
        // A post can be compared with the text, unless it is the text.
        List<string> itself = [.. new[] { _article?.ItemId, _editsDocument ? _documentItem?.ItemId : null }.OfType<string>()];
        List<string> attached = [.. InputItemIds(), .. new[] { _documentItem?.ItemId }.OfType<string>()];
        async Task<BlogCheckBasis> WithPostsAsync(BlogCheckBasis basis, IEnumerable<string> skip, string? language = null) =>
            MemoryCheck.IsChecked != true
                ? basis
                : await Task.Run(
                    () => BlogCheckBases.WithPosts(
                        basis,
                        PublishedPosts.Find(LibraryStore.FromSettings(settings), draft, BlogCheckBases.PostsPerCheck, skip, language),
                        draft),
                    cancellation);

        switch (kind)
        {
            case BlogCheckKind.Facts:
                // The text cannot be the proof of itself.
                return await WithPostsAsync(BlogCheckBases.Facts(
                    _documentTitle,
                    _editsDocument ? string.Empty : LocalOnlyText.ForPrompt(_documentItem, _documentMarkdown),
                    _sources.Sources), [.. itself, .. attached]);
            case BlogCheckKind.Style:
                return await WithPostsAsync(BlogCheckBases.Style(
                    VoiceBox.Text,
                    UseSamplesCheck.IsChecked == true ? VoiceProfileStore.FromSettings(settings).LoadSamples(SelectedLanguage) : []), itself, SelectedLanguage);
            case BlogCheckKind.Moral:
                BlogCheckBasis moral = BlogCheckBases.Moral(GlobalGuidanceStore.FromSettings(settings).Load().Moral);
                return moral.IsEmpty ? moral : await WithPostsAsync(moral, itself);
            default:
                if (MemoryCheck.IsChecked != true)
                {
                    return new BlogCheckBasis([], "Geometric memory is switched off for this session. Switch it on under Context.");
                }

                int room = Math.Max(4_000, settings.ClampMaxInputCharacters() / 4);
                return await Task.Run(
                    () => BlogCheckBases.Thinking(LibraryStore.FromSettings(settings), draft, room, itself, attached), cancellation);
        }
    }

    /// <summary>One check with its own button, result, and remarks.</summary>
    private sealed class CheckCard
    {
        private readonly BlogWindow _window;
        private readonly StackPanel _result = new();
        private readonly TextBlock _age;
        private readonly List<(BlogFinding Finding, TextBlock Line)> _states = [];
        private BlogCheckReport? _report;

        public CheckCard(BlogWindow window, BlogCheckKind kind)
        {
            _window = window;
            Run = window.SmallButton("Check");
            Run.ToolTip = "Checks the article as it is now";
            Run.Click += async (_, _) => await window.RunChecksAsync(kind);
            System.Windows.Automation.AutomationProperties.SetName(Run, "Check " + BlogPostService.CheckName(kind));
            DockPanel.SetDock(Run, Dock.Right);
            var title = new StackPanel();
            title.Children.Add(window.Line(BlogPostService.CheckName(kind), bold: true));
            title.Children.Add(window.Label(kind switch
            {
                BlogCheckKind.Facts => "Against the attached sources and your published posts",
                BlogCheckKind.Style => "Against your voice profile, your own texts, and your published posts",
                BlogCheckKind.Moral => "Against MORAL.md, with your published posts as context",
                _ => "Against your published posts, notes, articles, and discussions in memory and the library",
            }));
            var header = new DockPanel();
            header.Children.Add(Run);
            header.Children.Add(title);
            _age = window.Line(string.Empty);
            _age.Visibility = Visibility.Collapsed;
            _age.Foreground = (Brush)window.FindResource("RoleAInkBrush");
            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(_age);
            stack.Children.Add(_result);
            View = new Border { Style = (Style)window.FindResource("FolioPanel"), Margin = new Thickness(0, 0, 0, 12), Child = stack };
        }

        public Border View { get; }

        public Button Run { get; }

        public void RefreshAge(string? draft)
        {
            _age.Text = "The article changed after this check. Run it again to check the current text.";
            _age.Visibility = _report is not null && !LibraryContentIdentity.SameContent(_report.CheckedText, draft)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        /// <summary>A remark can be solved under Open points as well.</summary>
        public void RefreshPoints()
        {
            foreach (var (finding, line) in _states)
            {
                OpenPoint? point = _window._session?.PointOf(finding);
                bool done = point is { State: not OpenPointState.Open };
                line.Text = done ? $"{StateName(point!.State)}. {point.Outcome}" : string.Empty;
                line.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public void Show(BlogCheckReport report)
        {
            _report = report;
            _result.Children.Clear();
            _states.Clear();
            string outcome = report.Status switch
            {
                BlogCheckStatus.NothingToCompare => "Not checked: nothing to compare with",
                BlogCheckStatus.Unreadable => "No result",
                BlogCheckStatus.NoFindings => "No remarks",
                _ => report.Findings.Count == 1 ? "1 remark" : $"{report.Findings.Count} remarks",
            };
            _result.Children.Add(_window.Line(
                report.ModelLabel.Length > 0 ? $"{outcome} · {report.At:HH:mm} · {report.ModelLabel}" : $"{outcome} · {report.At:HH:mm}"));
            if (report.Message.Length > 0)
            {
                _result.Children.Add(_window.Line(report.Message));
            }

            foreach (BlogFinding finding in report.Findings)
            {
                _result.Children.Add(FindingView(finding, report));
            }

            if (report.ComparedWith.Count > 0)
            {
                _result.Children.Add(_window.Label("Compared with: " + string.Join("; ", report.ComparedWith)));
            }
        }

        private Border FindingView(BlogFinding finding, BlogCheckReport report)
        {
            var stack = new StackPanel();
            if (finding.Passage.Length > 0)
            {
                stack.Children.Add(_window.Quote(finding.Passage));
            }

            if (!finding.PassageFound)
            {
                stack.Children.Add(_window.Label(finding.Passage.Length > 0
                    ? "The model did not quote your article exactly. Show in text looks for the closest passage."
                    : "The model named no passage. Use Discuss to work out where this belongs."));
            }

            stack.Children.Add(_window.Line(finding.Problem));
            TextBlock state = _window.Line(string.Empty, bold: true);
            _states.Add((finding, state));
            stack.Children.Add(state);
            stack.Children.Add(_window.Label("Based on: " + finding.BasisTitle));
            if (finding.BasisQuote.Length > 0)
            {
                stack.Children.Add(_window.Quote(finding.BasisQuote));
            }

            if (finding.BasisWarning.Length > 0)
            {
                stack.Children.Add(_window.Label(finding.BasisWarning));
            }

            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var view = new Border
            {
                BorderBrush = (Brush)_window.FindResource("LineBrush"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(0, 8, 0, 0),
                Child = stack,
            };
            Button discuss = _window.SmallButton("Discuss");
            discuss.Click += (_, _) => _window.DiscussFinding(finding, report.Kind);
            Button dismiss = _window.SmallButton("Dismiss");
            dismiss.ToolTip = "Hides this remark and sets it aside. A new version of the article leaves the passage alone too. You can open it again under Open points.";
            dismiss.Click += (_, _) =>
            {
                _window._session?.Dismiss(finding);
                _result.Children.Remove(view);
                _window.PointsChanged();
            };
            if (finding.Passage.Length > 0)
            {
                Button show = _window.SmallButton("Show in text");
                show.Click += (_, _) => _window.ShowInArticle(
                    finding.Passage, null, "Check again", () => _ = _window.RunChecksAsync(report.Kind));
                buttons.Children.Add(show);
            }

            OpenPoint point = _window._session!.PointOf(finding)!;
            var help = new HelpPanel(_window, point);
            buttons.Children.Add(help.Button);

            buttons.Children.Add(discuss);
            buttons.Children.Add(dismiss);
            if (finding is { Suggestion: not null, Passage.Length: > 0 })
            {
                stack.Children.Add(_window.ChangeCard(_window._session!.SuggestionOf(point)));
            }

            stack.Children.Add(buttons);
            stack.Children.Add(help.Panel);
            return view;
        }
    }

    private void DiscussFinding(BlogFinding finding, BlogCheckKind kind)
    {
        if (finding.PassageFound)
        {
            ShowInArticle(finding.Passage, null, "Check again", () => _ = RunChecksAsync(kind));
        }

        string basis = finding.BasisQuote.Length > 0 ? $" ({finding.BasisTitle}: \u201C{finding.BasisQuote}\u201D)" : $" ({finding.BasisTitle})";
        AskUnderDiscuss($"The check \u201C{BlogPostService.CheckName(kind)}\u201D says: {finding.Problem}{basis}\n\nWhat do you suggest?");
    }

    private void AskUnderDiscuss(string question)
    {
        WorkTabs.SelectedIndex = 0;
        UserInput.Text = question;
        StatusText.Text = "Change the question if you want, then press Ask.";
        Dispatcher.BeginInvoke(() =>
        {
            UserInput.Focus();
            UserInput.CaretIndex = UserInput.Text.Length;
        }, DispatcherPriority.Input);
    }

    // ---- Small pieces ----

    private TextBlock Line(string text, bool bold = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private TextBlock Label(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)FindResource("FolioSecondaryText"),
        Margin = new Thickness(0, 4, 0, 0),
    };

    /// <summary>Quoted text that can be selected and copied.</summary>
    private Border Quote(string text) => new()
    {
        BorderBrush = (Brush)FindResource("LineStrongBrush"),
        BorderThickness = new Thickness(3, 0, 0, 0),
        Margin = new Thickness(0, 4, 0, 0),
        Padding = new Thickness(8, 0, 0, 0),
        Child = new TextBox
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
        },
    };

    private Button SmallButton(string text, string style = "FolioSmallButton") => new()
    {
        Content = text,
        Style = (Style)FindResource(style),
        Margin = new Thickness(0, 0, 8, 4),
    };
}
