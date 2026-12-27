using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;

namespace Folio.App;

/// <summary>
/// Where a change goes. When a passage occurs more than once, or is not there any more, Folio asks above the
/// article instead of refusing.
/// </summary>
public partial class BlogWindow
{
    private const string NothingChanged = "Nothing changed. You can still choose it again.";
    private const string AskedAbove = " Choose above the article.";

    private readonly HashSet<BlogChange> _placed = [];
    private Question? _question;
    private bool _selecting;

    /// <summary>One occurrence. It moves along when the text before it changes.</summary>
    private sealed class Spot(int start, string text)
    {
        public int Start { get; set; } = start;
        public string Text { get; } = text;
    }

    /// <summary>What the bar above the article is asking.</summary>
    private sealed class Question(Action<int> done)
    {
        public Action<int> Done { get; } = done;
        public List<Spot> Spots { get; init; } = [];
        public int At { get; set; }
        public int Changed { get; set; }

        /// <summary>The last place that changed.</summary>
        public Spot? Last { get; set; }

        /// <summary>Runs when the person selects something else, or puts the cursor somewhere.</summary>
        public Action? Selected { get; init; }
    }

    private bool StandsAt(string text, int? place) =>
        place is >= 0 and var start && start + text.Length <= DraftBox.Text.Length &&
        string.CompareOrdinal(DraftBox.Text, start, text, 0, text.Length) == 0;

    private void RememberPlace(BlogChange change, int start)
    {
        change.Near = start;
        _placed.Add(change);
    }

    /// <summary>Known places move along with text that is added or removed before them.</summary>
    private void MovePlaces(ICollection<TextChange> changes)
    {
        foreach (TextChange edit in changes)
        {
            int end = edit.Offset + edit.RemovedLength;
            int more = edit.AddedLength - edit.RemovedLength;
            foreach (Spot spot in _question?.Spots.Where(s => end <= s.Start) ?? [])
            {
                spot.Start += more;
            }

            foreach (BlogChange change in _placed)
            {
                // Text can come back exactly at the place where a passage was removed.
                bool removed = change.State == BlogChangeState.Accepted && change.New.Length == 0;
                if (end < change.Near || (end == change.Near && !removed))
                {
                    change.Near += more;
                }
            }
        }
    }

    /// <summary>The text of a change that is in the article now. After an undo that is the first passage again.</summary>
    private string InPlaceNow(BlogChange change)
    {
        if (change.State != BlogChangeState.Accepted)
        {
            return change.Old;
        }

        if (change.New.Length > 0 && StandsAt(change.New, change.Near))
        {
            return change.New;
        }

        return !StandsAt(change.Old, change.Near) &&
               (change.New.Length > 0
                   ? PassageFinder.Contains(DraftBox.Text, change.New)
                   : !PassageFinder.Contains(DraftBox.Text, change.Old))
            ? change.New
            : change.Old;
    }

    /// <summary>
    /// Puts text in the place of a passage. Null when that is done. Otherwise the bar above the article asks
    /// where, and this is the text for the card. <paramref name="done"/> always gets the number of places.
    /// </summary>
    private string? Place(BlogChange change, string old, string text, Action<int> done)
    {
        CloseQuestion();
        if (StandsAt(old, change.Near))
        {
            int near = change.Near!.Value;
            Put(near, old.Length, text);
            RememberPlace(change, near);
            done(1);
            return null;
        }

        IReadOnlyList<(int Start, int Length)> places = PassageFinder.All(DraftBox.Text, old);
        switch (places.Count)
        {
            case 0:
                return AskWhere(change, old, text, done);
            case 1:
                Put(places[0].Start, places[0].Length, text);
                RememberPlace(change, places[0].Start);
                done(1);
                return null;
            default:
                return AskWhich(change, places, text, done);
        }
    }

    private void Put(int start, int length, string text)
    {
        DraftBox.Select(start, length);
        DraftBox.SelectedText = text;
        SelectPlace(start, text.Length);
    }

    private void SelectPlace(int start, int length)
    {
        _selecting = true;
        // WPF draws a selection only in a text box that has had the focus.
        DraftBox.Focus();
        DraftBox.Select(start, length);
        DraftBox.UpdateLayout();
        int line = DraftBox.GetLineIndexFromCharacterIndex(start);
        if (line >= 0)
        {
            DraftBox.ScrollToLine(line);
        }

        _selecting = false;
        FocusBar();
    }

    private void FocusBar()
    {
        if (PassageBar.Visibility == Visibility.Visible && PassageBarButtons.Children.Count > 0)
        {
            PassageBarButtons.Children[0].Focus();
        }
    }

    // ---- The passage occurs more than once ----

    private string AskWhich(BlogChange change, IReadOnlyList<(int Start, int Length)> places, string text, Action<int> done)
    {
        int count = places.Count;
        _question = new Question(done) { Spots = Spots(places) };
        ShowBar(
            $"This passage occurs {count} times in your article. Which ones do you want to change?" + Becomes(text),
            ($"Change all {count}", () => ChangeRest(change, text)),
            ("One by one", () => AskNext(change, text)),
            ("Cancel", CloseQuestion));
        SelectPlace(places[0].Start, places[0].Length);
        return $"This passage occurs {count} times." + AskedAbove;
    }

    private List<Spot> Spots(IReadOnlyList<(int Start, int Length)> places) =>
        places.Select(p => new Spot(p.Start, DraftBox.Text.Substring(p.Start, p.Length))).ToList();

    private static string Becomes(string text) =>
        text.Length == 0 ? "\nIt will be removed." : $"\nBecomes: \u201C{Shorten(text, 160)}\u201D";

    /// <summary>Every place that is left, as one step for Ctrl+Z.</summary>
    private void ChangeRest(BlogChange change, string text)
    {
        if (_question is not { } question)
        {
            return;
        }

        List<Spot> left = question.Spots.Skip(question.At).Where(s => StandsAt(s.Text, s.Start)).ToList();
        question.At = question.Spots.Count;
        DraftBox.BeginChange();
        try
        {
            // From the end, so the places before it stay right.
            foreach (Spot spot in left.OrderByDescending(s => s.Start))
            {
                DraftBox.Select(spot.Start, spot.Text.Length);
                DraftBox.SelectedText = text;
            }
        }
        finally
        {
            DraftBox.EndChange();
        }

        question.Changed += left.Count;
        if (left.Count > 0)
        {
            question.Last = left[0];
            SelectPlace(left[0].Start, text.Length);
        }

        EndSteps(change);
    }

    private void AskNext(BlogChange change, string text)
    {
        if (_question is not { } question)
        {
            return;
        }

        while (question.At < question.Spots.Count &&
               !StandsAt(question.Spots[question.At].Text, question.Spots[question.At].Start))
        {
            // The person edited this one in the meantime.
            question.At++;
        }

        if (question.At == question.Spots.Count)
        {
            EndSteps(change);
            return;
        }

        Spot spot = question.Spots[question.At];
        int left = question.Spots.Count - question.At;
        var buttons = new List<(string, Action)>
        {
            ("Yes, change it", () =>
            {
                if (StandsAt(spot.Text, spot.Start))
                {
                    Put(spot.Start, spot.Text.Length, text);
                    question.Changed++;
                    question.Last = spot;
                }

                question.At++;
                AskNext(change, text);
            }),
            ("No, skip it", () =>
            {
                question.At++;
                AskNext(change, text);
            }),
        };
        if (left > 1)
        {
            buttons.Add(($"Change all {left} that are left", () => ChangeRest(change, text)));
        }

        buttons.Add(("Stop", () => EndSteps(change)));
        ShowBar($"{question.At + 1} of {question.Spots.Count}. Change this one?" + Becomes(text), [.. buttons]);
        SelectPlace(spot.Start, spot.Text.Length);
    }

    private void EndSteps(BlogChange change)
    {
        if (_question is { } question)
        {
            // One place is known from now on, so another version goes there. Several places are asked about again.
            change.Near = question.Changed == 1 ? question.Last!.Start : null;
            _placed.Add(change);
            StatusText.Text = question.Changed == 0
                ? "Nothing changed."
                : $"Changed {question.Changed} of {question.Spots.Count}. Ctrl+Z in the editor undoes it.";
            CloseQuestion();
        }
    }

    // ---- The passage is not there any more ----

    private string AskWhere(BlogChange change, string old, string text, Action<int> done)
    {
        if (old.Length > 0 && text.Length > 0 && PassageFinder.Find(DraftBox.Text, text, out int there, out int size) != PassageMatch.Missing)
        {
            _question = new Question(done);
            ShowBar(
                "The old passage is gone, and your article has the new text already. It is selected.",
                ("Close", CloseQuestion),
                ("Ask for a new proposal", () => AskAgain(change)));
            SelectPlace(there, size);
            return "Your article has this text already.";
        }

        bool found = PassageFinder.Closest(DraftBox.Text, old, out int start, out int length);
        bool chosen = found;
        void Selected()
        {
            chosen = true;
            if (PassageBarButtons.Children[0] is Button put)
            {
                put.Content = Label();
            }
        }

        string Label() => text.Length == 0 ? "Remove the selection"
            : !chosen || DraftBox.SelectionLength > 0 ? "Replace the selection"
            : "Put it at the cursor";
        _question = new Question(done) { Selected = Selected };
        ShowBar(
            (found
                ? "The text changed, so this exact passage is gone. The closest one is selected. Is this the place? You can also select another piece yourself."
                : "This passage is gone, and nothing looks like it. Select the text that it should replace, or click where it should go.") +
            Becomes(text),
            ("Replace the selection", () =>
            {
                if (!chosen || (text.Length == 0 && DraftBox.SelectionLength == 0))
                {
                    StatusText.Text = "Select a piece of the article first.";
                    DraftBox.Focus();
                    return;
                }

                int place = DraftBox.SelectionStart;
                Put(place, DraftBox.SelectionLength, text);
                RememberPlace(change, place);
                _question!.Changed = 1;
                CloseQuestion();
            }),
            ("Ask for a new proposal", () => AskAgain(change)),
            ("Cancel", CloseQuestion));
        // Without a passage, an old selection would look like the answer.
        SelectPlace(found ? start : DraftBox.SelectionStart, found ? length : 0);
        ((Button)PassageBarButtons.Children[0]).Content = Label();
        return "The article no longer has this exact passage." + AskedAbove;
    }

    /// <summary>Asks the writer for the same change to the text as it is now. The button is the start.</summary>
    private void AskAgain(BlogChange change)
    {
        CloseQuestion();
        WorkTabs.SelectedIndex = 0;
        string why = change.Why.Length > 0 ? $" The reason was: {change.Why}" : string.Empty;
        string question =
            $"You proposed to change \u201C{change.Old}\u201D to \u201C{change.New}\u201D.{why}\n\n" +
            "That passage has changed since. Look at the article as it is now. Propose the change again if it is still needed, and say so if it is not.";
        if (AskAButton.IsEnabled)
        {
            _ = AskAsync(askA: true, askB: false, question);
            return;
        }

        UserInput.Text = question;
        StatusText.Text = _busy
            ? "Folio is still working. The question is ready under Discuss; press Ask when it is done."
            : "The question is ready under Discuss. Choose a model that is ready, under Models, and press Ask.";
    }

    // ---- Show in text ----

    private void ShowInArticle(BlogChange change)
    {
        string text = InPlaceNow(change);
        if (text.Length == 0)
        {
            CloseQuestion();
            SelectPlace(Math.Min(change.Near ?? 0, DraftBox.Text.Length), 0);
            StatusText.Text = "You accepted that this passage was removed. The cursor is where it was. Ctrl+Z in the editor brings it back.";
            return;
        }

        ShowInArticle(text, change.Near, "Ask for a new proposal", () => AskAgain(change));
    }

    /// <summary>Selects the passage. The person can walk through it when it occurs more than once.</summary>
    private void ShowInArticle(string passage, int? near, string otherwise, Action act)
    {
        CloseQuestion();
        if (StandsAt(passage, near))
        {
            SelectPlace(near!.Value, passage.Length);
            return;
        }

        IReadOnlyList<(int Start, int Length)> places = PassageFinder.All(DraftBox.Text, passage);
        if (places.Count == 1)
        {
            SelectPlace(places[0].Start, places[0].Length);
            return;
        }

        if (places.Count > 1)
        {
            _question = new Question(_ => { }) { Spots = Spots(places) };
            ShowOccurrence(0);
            return;
        }

        bool found = PassageFinder.Closest(DraftBox.Text, passage, out int start, out int length);
        _question = new Question(_ => { });
        ShowBar(
            found
                ? "The text changed, so this exact passage is gone. The closest one is selected."
                : "This passage is gone, and nothing looks like it. You may have solved this already.",
            ("Close", CloseQuestion),
            (otherwise, () =>
            {
                CloseQuestion();
                act();
            }));
        if (found)
        {
            SelectPlace(start, length);
        }
    }

    private void ShowOccurrence(int step)
    {
        if (_question is not { } question)
        {
            return;
        }

        // Places that the person has edited since are no longer this passage.
        question.Spots.RemoveAll(s => !StandsAt(s.Text, s.Start));
        int count = question.Spots.Count;
        if (count == 0)
        {
            CloseQuestion();
            return;
        }

        question.At = ((question.At + step) % count + count) % count;
        ShowBar(
            $"This passage occurs {count} times. This is number {question.At + 1}.",
            ("Next", () => ShowOccurrence(1)),
            ("Previous", () => ShowOccurrence(-1)),
            ("Close", CloseQuestion));
        SelectPlace(question.Spots[question.At].Start, question.Spots[question.At].Text.Length);
    }

    // ---- The bar ----

    private void PlaceSelected()
    {
        if (!_selecting)
        {
            _question?.Selected?.Invoke();
        }
    }

    private void ShowBar(string text, params (string Label, Action Act)[] buttons)
    {
        PassageBarText.Text = text;
        PassageBarButtons.Children.Clear();
        foreach (var (label, act) in buttons)
        {
            Button button = SmallButton(label, PassageBarButtons.Children.Count == 0 ? "FolioPrimaryButton" : "FolioSmallButton");
            button.Click += (_, _) => act();
            PassageBarButtons.Children.Add(button);
        }

        PassageBar.Visibility = Visibility.Visible;
        PassageBar.UpdateLayout();
        FocusBar();
    }

    /// <summary>Tells the card what happened. Without an answer nothing changes.</summary>
    private void CloseQuestion()
    {
        Question? question = _question;
        _question = null;
        if (PassageBar.IsKeyboardFocusWithin)
        {
            // So Ctrl+Z works right away.
            DraftBox.Focus();
        }

        PassageBar.Visibility = Visibility.Collapsed;
        question?.Done(question.Changed);
    }
}
