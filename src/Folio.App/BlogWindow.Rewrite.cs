using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Folio.App.Ai;

namespace Folio.App;

/// <summary>Other versions of one passage, and the right-click menu of the article.</summary>
public partial class BlogWindow
{
    internal const int VersionCount = 5;

    private void DraftMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool selected = !string.IsNullOrWhiteSpace(DraftBox.SelectedText);
        DiscussPassageItem.IsEnabled = selected && AskAButton.IsEnabled;
        RewritePassageItem.IsEnabled = DiscussPassageItem.IsEnabled;
        string? why = _busy ? "Folio is still working on the last question"
            : !AskAButton.IsEnabled ? "Choose a model that is ready, under Models"
            : !selected ? "Select a piece of the article first"
            : null;
        DiscussPassageItem.ToolTip = why;
        RewritePassageItem.ToolTip = why;
        CheckPassageItem.IsEnabled = selected;
    }

    private void DiscussPassage_Click(object sender, RoutedEventArgs e)
    {
        WorkTabs.SelectedIndex = 0;
        StatusText.Text = "Type your question about the selected passage, then press Ask.";
        // After the menu has closed; it gives the focus back to the article.
        Dispatcher.BeginInvoke(() => UserInput.Focus(), DispatcherPriority.Input);
    }

    private async void RewritePassage_Click(object sender, RoutedEventArgs e) => await RewriteSelectionAsync();

    /// <summary>Asks for versions of the selected passage. The article changes only when the person uses one.</summary>
    internal async Task RewriteSelectionAsync()
    {
        string selection = DraftBox.SelectedText;
        string passage = selection.Trim();
        if (_busy || _session is null || passage.Length == 0)
        {
            return;
        }

        int start = DraftBox.SelectionStart + selection.IndexOf(passage, StringComparison.Ordinal);
        var change = new BlogChange(passage, passage, "You asked for other versions", _session.ModelALabel) { Near = start };
        WorkTabs.SelectedIndex = 0;
        var stack = new StackPanel();
        stack.Children.Add(Line("Other versions of this passage", bold: true));
        stack.Children.Add(Quote(passage));
        TextBlock result = Line(string.Empty);
        result.Visibility = Visibility.Collapsed;
        var versions = new VersionList(this, change, problem => Show(result, problem ?? UsedText));
        Button show = SmallButton("Show in text");
        show.Click += (_, _) => ShowInArticle(change.State == BlogChangeState.Accepted ? change.New : change.Old);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(versions.Button);
        buttons.Children.Add(show);
        stack.Children.Add(versions.Panel);
        stack.Children.Add(buttons);
        stack.Children.Add(result);
        Border card = Card(stack);
        TranscriptPanel.Children.Add(card);
        TranscriptScroll.ScrollToEnd();
        await versions.AskAsync();
        if (versions.Panel.Children.Count == 0)
        {
            // Stopped, or no usable answer. The status line says which.
            TranscriptPanel.Children.Remove(card);
            return;
        }

        card.BringIntoView();
    }

    private const string UsedText = "This version is in the article. Ctrl+Z in the editor undoes it.";

    private static void Show(TextBlock line, string text)
    {
        line.Text = text;
        line.Visibility = Visibility.Visible;
    }

    private Border Card(StackPanel content) => new()
    {
        Style = (Style)FindResource("FolioPanel"),
        BorderBrush = (Brush)FindResource("AccentBrush"),
        Margin = new Thickness(0, 0, 0, 12),
        Child = content,
    };

    /// <summary>
    /// Puts one version in the place of the passage, or of the version that stands there now. Null when done,
    /// otherwise the reason why not.
    /// </summary>
    internal string? UseVersion(BlogChange change, string text)
    {
        // After an undo the first passage is back, so look for that one as well.
        string? problem = change.State == BlogChangeState.Accepted ? Replace(change.New, text, change.Near) : null;
        if (change.State != BlogChangeState.Accepted || problem is not null)
        {
            problem = Replace(change.Old, text, change.Near);
        }

        if (problem is null)
        {
            change.New = text;
            change.State = BlogChangeState.Accepted;
            _session?.Keep(change);
            KeepForRecovery();
        }

        return problem;
    }

    /// <summary>The button and the list of versions on a card.</summary>
    private sealed class VersionList
    {
        private readonly BlogWindow _window;
        private readonly BlogChange _change;
        private readonly Action<string?> _used;
        private readonly List<string> _shown = [];

        public VersionList(BlogWindow window, BlogChange change, Action<string?> used)
        {
            _window = window;
            _change = change;
            _used = used;
            Button = window.SmallButton($"{VersionCount} other versions");
            Button.ToolTip = "The writer rewrites only this passage. Your article changes only when you use a version.";
            Button.Click += async (_, _) => await AskAsync();
        }

        public Button Button { get; }

        public StackPanel Panel { get; } = new();

        public async Task AskAsync()
        {
            BlogWindow window = _window;
            if (window._busy || window._session is not { } session)
            {
                window.StatusText.Text = "Folio is still working. Ask for other versions when it is done.";
                return;
            }

            if (ClientFactoryForTests is null &&
                ModelPairUi.OptionalPairProblem(AppSettings.Load(), window.SelectedPair()) is { } problem)
            {
                window.StatusText.Text = problem;
                return;
            }

            Button.IsEnabled = false;
            await window.RunBusyAsync(async cancellation =>
            {
                session.SetDraft(window.DraftBox.Text);
                window.PushSourcesToSession();
                window.StatusText.Text = $"{session.ModelALabel} is writing other versions…";
                IReadOnlyList<string> versions = await session.RewriteAsync(_change, VersionCount, _shown, cancellation);
                Panel.Children.Clear();
                foreach (string version in versions)
                {
                    _shown.Add(version);
                    Panel.Children.Add(View(version, Panel.Children.Count + 1));
                }

                Button.Content = $"{VersionCount} more";
                window.StatusText.Text = versions.Count == VersionCount
                    ? $"{VersionCount} versions. Your text changes only when you use one."
                    : $"The model gave {versions.Count} usable version(s) instead of {VersionCount}. Your text did not change.";
            });
            Button.IsEnabled = true;
        }

        private StackPanel View(string version, int number)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            stack.Children.Add(_window.Label($"Version {number}"));
            stack.Children.Add(_window.Quote(version));
            Button use = _window.SmallButton("Use this");
            use.HorizontalAlignment = HorizontalAlignment.Left;
            use.Margin = new Thickness(0, 4, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(use, $"Use version {number}");
            use.Click += (_, _) => _used(_window.UseVersion(_change, version));
            stack.Children.Add(use);
            return stack;
        }
    }
}
