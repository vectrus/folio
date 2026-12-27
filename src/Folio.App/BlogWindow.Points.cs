using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App;

/// <summary>
/// Everything that the article still needs, one point at a time: remarks from the checks, questions that the
/// draft asks, and points of the person. A point ends when it is solved, answered, or set aside.
/// </summary>
public partial class BlogWindow
{
    private readonly Dictionary<OpenPoint, string> _typedAnswers = [];
    private OpenPoint? _point;
    private (OpenPoint Point, OpenPointState State)? _shownPoint;

    /// <summary>The library item that the points are saved with. Null until the article is in the library.</summary>
    private string? _pointsItemId;

    private void ResetPoints(bool editsDocument)
    {
        _typedAnswers.Clear();
        _point = null;
        _shownPoint = null;
        PointCard.Children.Clear();
        AddPointPanel.Visibility = Visibility.Collapsed;
        NewPointBox.Clear();
        _pointsItemId = editsDocument ? _documentItem?.ItemId : null;
        if (_pointsItemId is { } id)
        {
            _session!.Restore(new OpenPointStore(LibraryStore.FromSettings()).Load(id));
        }
    }

    /// <summary>Text from sources for models on this computer only stays inside its own project, so its points are not kept.</summary>
    private void KeepPoints()
    {
        if (_session is not { IsLocalOnly: false } session || _pointsItemId is null)
        {
            return;
        }

        try
        {
            new OpenPointStore(LibraryStore.FromSettings()).Keep(_pointsItemId, session.Points);
        }
        catch (Exception ex)
        {
            CrashLog.Write("BlogWindow.KeepPoints", ex);
            StatusText.Text = "Folio could not save the open points with the article: " + ex.Message + " Save session… keeps them in the notes.";
        }
    }

    /// <summary>After a point was added, solved, answered, set aside, or opened again.</summary>
    private void PointsChanged()
    {
        KeepForRecovery();
        KeepPoints();
        RefreshPoints();
        RefreshVersionPlan();
    }

    private void RefreshPoints()
    {
        if (_session is not { } session)
        {
            return;
        }

        session.SyncPoints();
        foreach (CheckCard card in _checkCards.Values)
        {
            card.RefreshPoints();
        }

        List<OpenPoint> open = session.OpenPoints.ToList();
        PointsTab.Header = open.Count == 0 ? "Open points" : $"Open points ({open.Count})";
        PointsCount.Text = session.Points.Count == 0
            ? "No points yet"
            : $"{open.Count} open, {session.Points.Count - open.Count} done";
        PointsNote.Visibility = session.IsLocalOnly ? Visibility.Visible : Visibility.Collapsed;
        if (_point is null || !session.Points.Contains(_point))
        {
            _point = open.FirstOrDefault() ?? session.Points.LastOrDefault();
        }

        // What the person types here stays when only the list changes.
        if (_point is null)
        {
            _shownPoint = null;
            PointCard.Children.Clear();
        }
        else if (_shownPoint != (_point, _point.State))
        {
            ShowPointCard(session, _point);
        }

        RefreshPointsEnd(session, open.Count);
        PointList.Children.Clear();
        foreach (OpenPoint point in session.Points.OrderBy(p => p.State != OpenPointState.Open))
        {
            PointList.Children.Add(PointRow(point));
        }
    }

    /// <summary>What to do when nothing is open, or when nothing was found yet.</summary>
    private void RefreshPointsEnd(BlogPostService session, int open)
    {
        PointsEnd.Children.Clear();
        if (open > 0)
        {
            return;
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Add(string text, Action act, string style = "FolioSmallButton")
        {
            Button button = SmallButton(text, style);
            button.Click += (_, _) => act();
            buttons.Children.Add(button);
        }

        int checks = ChecksToRun().Length;
        if (session.Points.Count == 0)
        {
            PointsEnd.Children.Add(Line(
                "Points come from the checks, from questions that the draft asks you, and from you. " +
                "Select a passage and choose Add a point to say what it still needs."));
        }
        else
        {
            int Count(OpenPointState state) => session.Points.Count(p => p.State == state);
            PointsEnd.Children.Add(Line("No open points left", bold: true));
            PointsEnd.Children.Add(Line(
                $"{Count(OpenPointState.Solved)} solved, {Count(OpenPointState.Answered)} answered, {Count(OpenPointState.SetAside)} set aside. " +
                "You can open each one again in the list below."));
            List<OpenPoint> asked = FinishedQuestions(session);
            if (asked.Count > 0)
            {
                PointsEnd.Children.Add(Line(asked.Count == 1
                    ? "One question that is done still stands at the end of your article."
                    : $"{asked.Count} questions that are done still stand at the end of your article."));
                Add(asked.Count == 1 ? "Take it out of the article" : "Take them out of the article", () => TakeOut(asked), "FolioPrimaryButton");
            }

            if (Count(OpenPointState.Answered) > 0)
            {
                PointsEnd.Children.Add(Line("Your answers go into the text when the writer makes a new version."));
            }

            Add("Write a new version…", () => NewVersion_Click(this, new RoutedEventArgs()));
            Add("Save article", () => SaveArticle());
        }

        if (checks > 0)
        {
            Add(checks == 4 ? "Run the four checks" : $"Run {Many(checks, "check")} on the current text", () => _ = RunChecksAsync(ChecksToRun()));
        }

        PointsEnd.Children.Add(buttons);
    }

    private Button PointRow(OpenPoint point)
    {
        var text = new TextBlock
        {
            Text = $"{StateName(point.State)} · {point.Label}: {Shorten(point.Text, 110)}",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = point == _point ? FontWeights.SemiBold : FontWeights.Normal,
        };
        Button row = SmallButton(string.Empty);
        row.Content = text;
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.HorizontalContentAlignment = HorizontalAlignment.Left;
        row.Margin = new Thickness(0, 4, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(row, text.Text);
        row.Click += (_, _) => GoToPoint(point);
        return row;
    }

    private static string StateName(OpenPointState state) => state == OpenPointState.SetAside ? "Set aside" : state.ToString();

    /// <summary>Shows one point, and its passage in the article.</summary>
    private void GoToPoint(OpenPoint point)
    {
        PointsTab.IsSelected = true;
        _point = point;
        _shownPoint = null;
        RefreshPoints();
        PointsScroll.ScrollToTop();
        ShowPointInArticle(point, onlyWhenThere: true);
        if (PassageBar.Visibility != Visibility.Visible)
        {
            // Not in the article: there, the next key would replace the selected passage.
            Dispatcher.BeginInvoke(() => Descendants<Button>(PointCard).FirstOrDefault(b => b.IsVisible)?.Focus(), DispatcherPriority.Input);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (T deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }

    private void NextPoint()
    {
        if (_session is not { } session)
        {
            return;
        }

        session.SyncPoints();
        List<OpenPoint> all = session.Points.ToList();
        int at = _point is null ? -1 : all.IndexOf(_point);
        if (all.Skip(at + 1).Concat(all.Take(at + 1)).FirstOrDefault(p => p.State == OpenPointState.Open) is { } next)
        {
            GoToPoint(next);
        }
        else
        {
            RefreshPoints();
        }
    }

    private void ShowPointInArticle(OpenPoint point, bool onlyWhenThere = false)
    {
        CloseQuestion();
        string passage = point switch
        {
            { State: OpenPointState.Solved, Became: { Length: > 0 } became } => became,
            { Passage.Length: > 0 } => point.Passage,
            { Kind: OpenPointKind.Question } => point.Text,
            _ => string.Empty,
        };
        if (passage.Length == 0 ||
            (onlyWhenThere && point.State != OpenPointState.Open && !PassageFinder.Contains(DraftBox.Text, passage)))
        {
            return;
        }

        ShowInArticle(passage, null, "I solved this", () => EndPoint(point, OpenPointState.Solved, "You solved this yourself."));
    }

    private void EndPoint(OpenPoint point, OpenPointState state, string outcome)
    {
        BlogPostService.Decide(point, state, outcome);
        PointsChanged();
        PointsScroll.ScrollToTop();
        StatusText.Text = _session!.OpenPoints.Count() is > 0 and var left ? $"{Many(left, "point")} left." : "No open points left.";
    }

    private void ShowPointCard(BlogPostService session, OpenPoint point)
    {
        _shownPoint = (point, point.State);
        List<OpenPoint> open = session.OpenPoints.ToList();
        var stack = new StackPanel();
        stack.Children.Add(Line(
            point.State == OpenPointState.Open ? $"Point {open.IndexOf(point) + 1} of {open.Count} open" : StateName(point.State), bold: true));
        stack.Children.Add(Label(point.Label));
        if (point.Passage.Length > 0)
        {
            stack.Children.Add(Quote(point.Passage));
        }

        stack.Children.Add(Line(point.Text));
        if (point.Basis.Length > 0)
        {
            stack.Children.Add(Label("Based on: " + point.Basis));
        }

        if (point.Outcome.Length > 0)
        {
            stack.Children.Add(Line(point.Outcome, bold: true));
        }

        if (point.State == OpenPointState.Open)
        {
            AddWaysToSolve(session, point, stack, open.Count);
        }
        else
        {
            AddOutcome(session, point, stack, open.Count);
        }

        PointCard.Children.Clear();
        PointCard.Children.Add(Card(stack));
    }

    private Button PointButton(Panel panel, string text, string tip, Action act, string style = "FolioSmallButton")
    {
        Button button = SmallButton(text, style);
        button.ToolTip = tip.Length > 0 ? tip : null;
        button.Click += (_, _) => act();
        panel.Children.Add(button);
        return button;
    }

    private void AddWaysToSolve(BlogPostService session, OpenPoint point, StackPanel stack, int open)
    {
        var answer = new TextBox
        {
            Text = _typedAnswers.GetValueOrDefault(point, point.Answer),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 48,
            MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 4, 0, 0),
        };
        string name = point.Kind == OpenPointKind.Question ? "Your answer" : "What you know or want (optional)";
        System.Windows.Automation.AutomationProperties.SetName(answer, name);
        answer.TextChanged += (_, _) => _typedAnswers[point] = answer.Text;
        var help = new HelpPanel(this, point, () => answer.Text.Trim());
        if (point is { Suggestion: not null, Passage.Length: > 0 } && session.SuggestionOf(point) is { State: not BlogChangeState.Rejected } suggested)
        {
            stack.Children.Add(ChangeCard(suggested));
        }

        stack.Children.Add(Label(name));
        stack.Children.Add(answer);
        bool Typed()
        {
            if (answer.Text.Trim().Length > 0)
            {
                point.Answer = answer.Text.Trim();
                return true;
            }

            StatusText.Text = "Type your answer first. When you do not have one, look for a source, or set the point aside.";
            answer.Focus();
            return false;
        }

        var solve = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        solve.Children.Add(help.Button);
        PointButton(solve, "Work my answer into the text", "The writer proposes where and how. Your article changes only when you accept it.", () =>
        {
            if (Typed())
            {
                _ = help.UseAnswerAsync();
            }
        });
        PointButton(solve, "Only save my answer", "Ends this point. The next new version of the article uses your answer.", () =>
        {
            if (Typed())
            {
                EndPoint(point, OpenPointState.Answered, "You answered this. The next new version of the article uses your answer.");
            }
        });
        stack.Children.Add(solve);
        stack.Children.Add(help.Panel);
        var rest = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (point.Passage.Length > 0 || point.Kind == OpenPointKind.Question)
        {
            PointButton(rest, "Show in text", string.Empty, () => ShowPointInArticle(point));
        }

        PointButton(rest, "I solved this", "For when you changed the text yourself", () => EndPoint(point, OpenPointState.Solved, "You solved this yourself."));
        PointButton(rest, "Set aside", "Nothing acts on it any more. You can open it again.", () => EndPoint(point, OpenPointState.SetAside, "You set this aside."));
        if (point.Passage.Length > 0)
        {
            PointButton(rest, "Remove the passage", "Takes the passage out of the article. Ctrl+Z in the editor brings it back.", () =>
            {
                var change = new BlogChange(point.Passage, string.Empty, "You removed it", string.Empty) { Point = point };
                if (Accept(change, places =>
                    {
                        if (places > 0)
                        {
                            session.Keep(change);
                        }
                    }) is { } question)
                {
                    StatusText.Text = question;
                }
            });
        }

        PointButton(rest, "Discuss", "Puts this point in the question box under Discuss", () => DiscussPoint(point));
        if (open > 1)
        {
            PointButton(rest, "Next point", "Leaves this one open", NextPoint);
        }

        stack.Children.Add(rest);
        if (point.Help is { } earlier)
        {
            help.Show(earlier, string.Empty);
        }
    }

    private void AddOutcome(BlogPostService session, OpenPoint point, StackPanel stack, int open)
    {
        if (point.Answer.Length > 0)
        {
            stack.Children.Add(Label("Your answer"));
            stack.Children.Add(Quote(point.Answer));
        }

        if (point.Became is { Length: > 0 } became)
        {
            stack.Children.Add(Label("Now in the article"));
            stack.Children.Add(Quote(became));
        }

        if (point.SourceTitle is { } source)
        {
            stack.Children.Add(Label("Source: " + source + (point.SourceUrl is { } url ? " " + url : string.Empty)));
            if (!string.IsNullOrEmpty(point.SourceQuote))
            {
                stack.Children.Add(Quote(point.SourceQuote));
            }
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (open > 0)
        {
            PointButton(buttons, "Next point", string.Empty, NextPoint, "FolioPrimaryButton");
            if (FinishedQuestions(session).Contains(point))
            {
                PointButton(buttons, "Take the question out of the article", "Ctrl+Z in the editor brings it back.", () => TakeOut([point]));
            }
        }

        PointButton(buttons, "Open again", "The text of the article stays as it is.", () =>
        {
            BlogPostService.Reopen(point);
            PointsChanged();
        });
        stack.Children.Add(buttons);
    }

    // ---- Questions at the end of the draft ----

    private List<OpenPoint> FinishedQuestions(BlogPostService session) => session.Points
        .Where(p => p is { Kind: OpenPointKind.Question, State: not OpenPointState.Open } &&
                    BlogReplyParser.QuestionPlace(DraftBox.Text, p.Text) is not null)
        .ToList();

    private void TakeOut(IReadOnlyList<OpenPoint> points)
    {
        CloseQuestion();
        DraftBox.BeginChange();
        try
        {
            foreach (OpenPoint point in points)
            {
                if (BlogReplyParser.QuestionPlace(DraftBox.Text, point.Text) is var (start, length))
                {
                    DraftBox.Select(start, length);
                    DraftBox.SelectedText = string.Empty;
                }
            }
        }
        finally
        {
            DraftBox.EndChange();
        }

        _shownPoint = null;
        PointsChanged();
        StatusText.Text = "Taken out of the article. Ctrl+Z in the editor brings it back.";
    }

    // ---- Points of the person ----

    private void AddPoint_Click(object sender, RoutedEventArgs e)
    {
        PointsTab.IsSelected = true;
        AddPointPanel.Visibility = Visibility.Visible;
        PointsScroll.ScrollToTop();
        RefreshNewPointPassage(chosen: true);
        // After the menu has closed; it gives the focus back to the article.
        Dispatcher.BeginInvoke(() => NewPointBox.Focus(), DispatcherPriority.Input);
    }

    /// <param name="chosen">Folio selects passages as well, to show them. Those do not go with a new point unasked.</param>
    private void RefreshNewPointPassage(bool chosen)
    {
        string selected = DraftBox.SelectedText;
        bool any = !string.IsNullOrWhiteSpace(selected);
        NewPointPassage.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        NewPointPassage.IsChecked = any && chosen;
        NewPointPassageText.Text = any ? $"About the selected passage: \u201C{Shorten(selected, 90)}\u201D" : string.Empty;
    }

    private void SaveNewPoint_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not { } session)
        {
            return;
        }

        string text = NewPointBox.Text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "Say what the article still needs, then press Add.";
            NewPointBox.Focus();
            return;
        }

        OpenPoint added = session.AddPoint(text, NewPointPassage.IsChecked == true ? DraftBox.SelectedText : string.Empty);
        NewPointBox.Clear();
        AddPointPanel.Visibility = Visibility.Collapsed;
        if (_point?.State != OpenPointState.Open)
        {
            _point = added;
        }

        _shownPoint = null;
        PointsChanged();
        StatusText.Text = $"Added. {Many(session.OpenPoints.Count(), "open point")}.";
    }

    private void CancelNewPoint_Click(object sender, RoutedEventArgs e) => AddPointPanel.Visibility = Visibility.Collapsed;

    private void DiscussPoint(OpenPoint point)
    {
        if (point is { Kind: OpenPointKind.Remark, Check: { } check })
        {
            DiscussFinding(point.AsFinding(), check);
            return;
        }

        ShowPointInArticle(point, onlyWhenThere: true);
        AskUnderDiscuss((point.Kind == OpenPointKind.Question ? "The draft asks me: " : "This is still open: ") + point.Text + "\n\nWhat do you suggest?");
    }
}
