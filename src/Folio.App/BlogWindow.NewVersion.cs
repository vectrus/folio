using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App;

/// <summary>
/// A complete new version of the article, made from the current text, the checks, and what the person said and
/// decided. It stands beside the current text until the person uses it.
/// </summary>
public partial class BlogWindow
{
    private const string MemoryNote = "The writer also gets your sources, your voice profile, and MORAL.md, and passages from your library and memory when that is on.";

    private readonly StackPanel _versionPlan = new();
    private readonly StackPanel _versionResult = new();
    private TextBox? _versionAnswers;
    private Button? _writeVersion;
    private Button? _checkFirst;
    private BlogVersion? _version;
    private TextBlock? _versionAge;
    private RichTextBox? _comparison;
    private TextBlock? _comparisonNote;
    private CheckBox? _markChanges;

    /// <summary>The text that the new version replaced. Null while the version is not in the article.</summary>
    private string? _textBeforeVersion;

    internal BlogVersion? VersionForTests => _version;

    private void NewVersion_Click(object sender, RoutedEventArgs e)
    {
        NewVersionTab.IsSelected = true;
        RefreshVersionPlan();
    }

    private void ResetNewVersion()
    {
        _version = null;
        _textBeforeVersion = null;
        _placed.Clear();
        _versionResult.Children.Clear();
        CloseQuestion();
        _versionAnswers = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 72,
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 4, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(_versionAnswers, "Answers and wishes");
        _writeVersion = SmallButton("Write a new version", "FolioPrimaryButton");
        _writeVersion.Click += async (_, _) => await WriteNewVersionAsync();
        _checkFirst = SmallButton(string.Empty);
        _checkFirst.ToolTip = "One question to a model for each check. You do not have to: a new version can also be written without.";
        _checkFirst.Click += async (_, _) => await RunChecksAsync(ChecksToRun());
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_writeVersion);
        buttons.Children.Add(_checkFirst);
        var stack = new StackPanel();
        stack.Children.Add(Line("Rewrite the whole article", bold: true));
        stack.Children.Add(Label(
            "The writer makes a complete article from the text as it is now, with your own edits. You compare it first. Your text stays until you use the new version."));
        stack.Children.Add(_versionPlan);
        stack.Children.Add(Label("Answers and wishes (optional)"));
        stack.Children.Add(_versionAnswers);
        stack.Children.Add(buttons);
        NewVersionPanel.Children.Clear();
        NewVersionPanel.Children.Add(_versionResult);
        NewVersionPanel.Children.Add(new Border { Style = (Style)FindResource("FolioPanel"), Margin = new Thickness(0, 0, 0, 12), Child = stack });
        NewVersionPanel.IsVisibleChanged -= NewVersionPanel_IsVisibleChanged;
        NewVersionPanel.IsVisibleChanged += NewVersionPanel_IsVisibleChanged;
        RefreshVersionPlan();
    }

    // A decision under Discuss or Checks changes what goes along.
    private void NewVersionPanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshVersionPlan();

    private BlogCheckKind[] ChecksToRun() => _session is not { } session
        ? []
        : Enum.GetValues<BlogCheckKind>()
            .Where(k => !session.Reports.TryGetValue(k, out BlogCheckReport? report) || session.IsOutdated(report))
            .ToArray();

    /// <summary>Shows what the writer will get, so the person can see what is missing.</summary>
    private void RefreshVersionPlan()
    {
        if (_session is not { } session || _writeVersion is null)
        {
            return;
        }

        _versionPlan.Children.Clear();
        _versionPlan.Children.Add(Line("What goes along:"));
        foreach (BlogCheckKind kind in Enum.GetValues<BlogCheckKind>())
        {
            _versionPlan.Children.Add(Line($"•  {BlogPostService.CheckName(kind)}: {CheckState(session, kind)}"));
        }

        int solved = session.Points.Count(p => p.State is OpenPointState.Solved or OpenPointState.Answered);
        int aside = session.Points.Count(p => p.State == OpenPointState.SetAside);
        int open = session.OpenPoints.Count();
        _versionPlan.Children.Add(Line($"•  Open points: {open} open, {solved} solved or answered, {aside} set aside"));
        int accepted = session.Changes.Count(session.IsInArticle);
        int rejected = session.Changes.Count(c => c.State == BlogChangeState.Rejected);
        int said = session.Turns.Count(t => t.Speaker == RedTeamSpeaker.User);
        _versionPlan.Children.Add(Line($"•  Your decisions about changes: {accepted} accepted, {rejected} rejected"));
        _versionPlan.Children.Add(Line($"•  Discuss: {(said == 0 ? "nothing said yet" : Many(said, "message") + " from you, with the answers")}"));
        _versionPlan.Children.Add(Label(MemoryNote));
        if (open > 0)
        {
            Button go = SmallButton("Go through the open points first");
            go.ToolTip = "What you solve or answer there goes along, with its sources. You do not have to: the writer also gets the points that are open.";
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(0, 8, 0, 0);
            go.Click += (_, _) => GoToFirstOpenPoint();
            _versionPlan.Children.Add(go);
        }

        IReadOnlyList<string> questions = BlogReplyParser.Questions(DraftBox.Text);
        if (questions.Count > 0)
        {
            _versionPlan.Children.Add(Line("Your article still asks you this. An answer below, or under Discuss, goes into the text."));
            foreach (string question in questions)
            {
                _versionPlan.Children.Add(Quote(question));
            }
        }

        int checks = ChecksToRun().Length;
        bool ready = !_busy && session.HasDraft;
        _writeVersion.Content = _version is null ? "Write a new version" : "Write another version";
        _writeVersion.IsEnabled = ready;
        _checkFirst!.Content = checks == 4 ? "Run the four checks first" : $"Run {Many(checks, "check")} first";
        _checkFirst.Visibility = checks == 0 ? Visibility.Collapsed : Visibility.Visible;
        _checkFirst.IsEnabled = ready;
    }

    private static string Many(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

    private static string CheckState(BlogPostService session, BlogCheckKind kind)
    {
        if (!session.Reports.TryGetValue(kind, out BlogCheckReport? report))
        {
            return "not run yet";
        }

        int open = session.OpenPoints.Count(p => p.Kind == OpenPointKind.Remark && p.Check == kind);
        string state = report.Status switch
        {
            BlogCheckStatus.NothingToCompare => "nothing to compare with",
            BlogCheckStatus.Unreadable => "no result",
            BlogCheckStatus.NoFindings => "no remarks",
            _ => open == 0 ? "every remark is solved or dismissed" : Many(open, "open remark"),
        };
        return session.IsOutdated(report) ? state + ", but the text changed after it" : state;
    }

    /// <summary>Writes the new version. The article stays as it is.</summary>
    internal async Task WriteNewVersionAsync()
    {
        if (_busy || _session is not { HasDraft: true } session)
        {
            return;
        }

        AppSettings settings = AppSettings.Load();
        if (ClientFactoryForTests is null && ModelPairUi.OptionalPairProblem(settings, SelectedPair()) is { } problem)
        {
            StatusText.Text = problem;
            return;
        }

        await RunBusyAsync(async cancellation =>
        {
            session.SetDraft(DraftBox.Text);
            string answers = _versionAnswers!.Text.Trim();
            if (answers.Length > 0)
            {
                // Part of the discussion, so later answers and versions know it as well.
                session.AddUserTurn("My answers and wishes for a new version of the article:\n\n" + answers);
                AppendTurn(session.Turns[^1]);
                _versionAnswers.Clear();
            }

            StatusText.Text = "Looking in your library and memory…";
            string about = string.Join("\n\n", answers, _documentMarkdown, session.Draft);
            AttachNamedDocuments(await Task.Run(FindNamedDocuments(about), cancellation));
            string memory = MemoryCheck.IsChecked == true
                ? await SessionWindowSupport.RefreshMemoryMarkdownAsync(
                    settings,
                    _sources.CombinedSearchText(_documentTitle, session.Draft!) + "\n\n" + answers,
                    answers,
                    includeMemory: true,
                    cancellation,
                    ReachForArticle(SourceBudgetAfterStart(settings)))
                : string.Empty;
            session.UpdateAssistContext(memoryContext: memory);
            PushSourcesToSession();
            StatusText.Text = $"{session.ModelALabel} is writing a new version. You can keep reading; your text stays as it is…";
            ShowVersion(await session.WriteNewVersionAsync(cancellation));
            KeepForRecovery();
            StatusText.Text = "The new version is under New version, beside your text. Your text changes only when you use it.";
        });
    }

    private void ShowVersion(BlogVersion version)
    {
        _version = version;
        _textBeforeVersion = null;
        NewVersionTab.IsSelected = true;
        ShowVersionCard();
        NewVersionScroll.ScrollToTop();
    }

    private void ShowVersionCard()
    {
        BlogVersion version = _version!;
        bool used = _textBeforeVersion is not null;
        var stack = new StackPanel();
        stack.Children.Add(Line($"New version · {version.At:HH:mm} · {version.ModelLabel}", bold: true));
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (used)
        {
            stack.Children.Add(Line("This version is in the article. Ctrl+Z in the editor brings your earlier text back."));
            Button back = SmallButton("Put my earlier text back");
            back.Click += (_, _) => PutEarlierTextBack();
            buttons.Children.Add(back);
        }
        else
        {
            Button use = SmallButton("Use this version", "FolioPrimaryButton");
            use.ToolTip = "Puts this version in the article. Ctrl+Z in the editor brings your text back.";
            use.Click += (_, _) => UseNewVersion();
            Button keep = SmallButton("Keep my text");
            keep.Click += (_, _) => KeepMyText();
            buttons.Children.Add(use);
            buttons.Children.Add(keep);
        }

        stack.Children.Add(buttons);
        _versionAge = Line("You changed the article after this version was written, so those edits are not in it. They are marked below as removed or changed. Write another version to include them.");
        _versionAge.Foreground = (Brush)FindResource("RoleAInkBrush");
        stack.Children.Add(_versionAge);
        if (version.Questions.Count > 0)
        {
            stack.Children.Add(Line("Only you can answer this. Type your answers below, then write another version:", bold: true));
            foreach (string question in version.Questions)
            {
                stack.Children.Add(Quote(question));
            }
        }

        IReadOnlyList<OpenPoint> left = (used ? _session!.OpenPoints : _session!.OpenAfter(version))
            .Where(p => !version.Questions.Contains(p.Text)).ToList();
        if (left.Count > 0)
        {
            stack.Children.Add(Line(left.Count == 1 ? "One point is still open in this version:" : $"{left.Count} points are still open in this version:", bold: true));
            foreach (OpenPoint point in left)
            {
                stack.Children.Add(Quote(point.Text));
            }

            Button go = SmallButton("Go through the open points");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(0, 8, 0, 0);
            go.Click += (_, _) => GoToFirstOpenPoint();
            stack.Children.Add(go);
        }

        if (version.Warnings.Count > 0)
        {
            stack.Children.Add(Line("Folio compared this version with your material. Look at this before you use it:", bold: true));
            foreach (string warning in version.Warnings)
            {
                stack.Children.Add(Quote(warning));
            }
        }

        if (version.Report.Length > 0)
        {
            stack.Children.Add(Line("What the writer says it did:", bold: true));
            stack.Children.Add(Quote(version.Report));
        }

        _markChanges = new CheckBox { Content = "Mark the changes", IsChecked = true, Margin = new Thickness(0, 12, 0, 4) };
        _markChanges.Click += (_, _) => RefreshComparison();
        stack.Children.Add(_markChanges);
        _comparisonNote = Label(string.Empty);
        stack.Children.Add(_comparisonNote);
        _comparison = new RichTextBox
        {
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 8, 0, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        System.Windows.Automation.AutomationProperties.SetName(_comparison, "The new version compared with your text");
        stack.Children.Add(_comparison);
        _versionResult.Children.Clear();
        _versionResult.Children.Add(Card(stack));
        RefreshVersionAge();
        RefreshComparison();
        RefreshVersionPlan();
    }

    private void UseNewVersion()
    {
        if (_version is not { } version)
        {
            return;
        }

        CloseQuestion();
        _textBeforeVersion = DraftBox.Text;
        ReplaceArticle(version.Article);
        _session!.SettleByVersion(version);
        PointsChanged();
        ShowVersionCard();
        StatusText.Text = "The new version is in the article. Ctrl+Z in the editor brings your earlier text back. Run the checks again to check the new text.";
    }

    private void PutEarlierTextBack()
    {
        string earlier = _textBeforeVersion!;
        CloseQuestion();
        _textBeforeVersion = null;
        ReplaceArticle(earlier);
        _session!.ReopenAfterVersion();
        PointsChanged();
        ShowVersionCard();
        StatusText.Text = "Your earlier text is back. The new version stays here, so you can still use it.";
    }

    private void GoToFirstOpenPoint()
    {
        if (_session?.OpenPoints.FirstOrDefault() is { } point)
        {
            GoToPoint(point);
        }
    }

    private void KeepMyText()
    {
        _versionResult.Children.Clear();
        _comparison = null;
        Button again = SmallButton("Show the last new version");
        again.HorizontalAlignment = HorizontalAlignment.Left;
        again.Margin = new Thickness(0, 0, 0, 12);
        again.Click += (_, _) => ShowVersionCard();
        _versionResult.Children.Add(again);
        StatusText.Text = "Your text stays as it is. Say what you want differently and write another version, or go on editing.";
    }

    /// <summary>Through the selection, so Ctrl+Z also undoes a replaced article.</summary>
    private void ReplaceArticle(string text)
    {
        DraftBox.SelectAll();
        DraftBox.SelectedText = text;
        DraftBox.Select(0, 0);
        DraftBox.ScrollToHome();
    }

    private void RefreshNewVersion()
    {
        RefreshVersionPlan();
        if (_textBeforeVersion is null)
        {
            RefreshComparison();
            return;
        }

        if (LibraryContentIdentity.SameContent(_textBeforeVersion, DraftBox.Text))
        {
            // Ctrl+Z brought the earlier text back.
            _textBeforeVersion = null;
            _session!.ReopenAfterVersion();
            ShowVersionCard();
        }
    }

    private void RefreshVersionAge()
    {
        if (_versionAge is not null && _version is { } version)
        {
            _versionAge.Visibility = _textBeforeVersion is null && !LibraryContentIdentity.SameContent(version.Basis, DraftBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    /// <summary>Compares with the text of this moment, or with the text that the version replaced.</summary>
    private void RefreshComparison()
    {
        if (_version is not { } version || _comparison is null)
        {
            return;
        }

        IReadOnlyList<DiffLine> lines = ArticleDiff.Compare(_textBeforeVersion ?? DraftBox.Text, version.Article);
        int added = lines.Count(l => l.IsNew);
        int gone = lines.Count(l => l.IsGone);
        int changed = lines.Count(l => !l.IsSame && !l.IsNew && !l.IsGone);
        _comparisonNote!.Text = changed + added + gone == 0
            ? "This version is the same as your text."
            : $"{Many(changed, "paragraph")} changed, {added} new, {gone} removed. Underlined is new; crossed out is gone.";
        bool mark = _markChanges!.IsChecked == true;
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = FontFamily,
            FontSize = DraftBox.FontSize,
            TextAlignment = TextAlignment.Left,
        };
        foreach (DiffLine line in lines.Where(l => mark || !l.IsGone))
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
            foreach (DiffRun part in line.Runs.Where(r => mark || r.Kind != DiffKind.Removed))
            {
                var run = new Run(part.Text);
                if (mark && part.Kind == DiffKind.Added)
                {
                    run.Background = (Brush)FindResource("AccentSoftBrush");
                    run.Foreground = (Brush)FindResource("AccentHoverBrush");
                    run.TextDecorations = TextDecorations.Underline;
                }
                else if (mark && part.Kind == DiffKind.Removed)
                {
                    run.Background = (Brush)FindResource("RoleABackBrush");
                    run.Foreground = (Brush)FindResource("RoleAInkBrush");
                    run.TextDecorations = TextDecorations.Strikethrough;
                }

                paragraph.Inlines.Add(run);
            }

            if (line.Runs[^1].Text.Length > 0 && string.Concat(line.Runs.Select(r => r.Text)).StartsWith('#'))
            {
                paragraph.FontWeight = FontWeights.SemiBold;
            }

            document.Blocks.Add(paragraph);
        }

        _comparison.Document = document;
    }
}
