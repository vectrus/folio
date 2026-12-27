using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App;

/// <summary>Help with a remark from a check: look for a source, and propose ways to solve it.</summary>
public partial class BlogWindow
{
    internal static BlogSupportFinder? SupportFinderForTests { get; set; }

    /// <summary>The button under a remark, and what it found.</summary>
    private sealed class HelpPanel
    {
        private readonly BlogWindow _window;
        private readonly BlogFinding _finding;
        private readonly BlogCheckKind _kind;

        public HelpPanel(BlogWindow window, BlogFinding finding, BlogCheckKind kind)
        {
            _window = window;
            _finding = finding;
            _kind = kind;
            bool facts = kind == BlogCheckKind.Facts;
            Button = window.SmallButton(facts ? "Find a source or solution" : "Help me solve this");
            Button.ToolTip = facts
                ? "Looks in your library, and on the web when Web search is on. The writer then proposes ways to solve this. Your article changes only when you accept one."
                : "The writer proposes ways to solve this. Your article changes only when you accept one.";
            Button.Click += async (_, _) => await FindAsync();
        }

        public Button Button { get; }

        public StackPanel Panel { get; } = new();

        private async Task FindAsync()
        {
            BlogWindow window = _window;
            if (window._busy || window._session is not { } session)
            {
                window.StatusText.Text = "Folio is still working. Ask for help when it is done.";
                return;
            }

            AppSettings settings = AppSettings.Load();
            if (ClientFactoryForTests is null && ModelPairUi.OptionalPairProblem(settings, window.SelectedPair()) is { } problem)
            {
                window.StatusText.Text = problem;
                return;
            }

            Button.IsEnabled = false;
            await window.RunBusyAsync(async cancellation =>
            {
                session.SetDraft(window.DraftBox.Text);
                var supports = new List<BlogSupport>();
                string searched = string.Empty;
                if (_kind == BlogCheckKind.Facts)
                {
                    searched = await SearchAsync(session, settings, supports, cancellation);
                }

                window.StatusText.Text = $"{session.ModelALabel} is working on a solution…";
                Show(await session.SolveAsync(_finding, _kind, supports, cancellation), searched);
                window.StatusText.Text = "Your text changes only when you accept a solution.";
            });
            Button.IsEnabled = true;
        }

        private async Task<string> SearchAsync(
            BlogPostService session, AppSettings settings, List<BlogSupport> supports, CancellationToken cancellation)
        {
            var searched = new List<string>();
            IReadOnlyList<string> queries = [];
            bool web = _window.WebSearchCheck.IsChecked == true && !session.IsLocalOnly;
            if (web)
            {
                _window.StatusText.Text = "Choosing search words…";
                queries = await session.SuggestQueriesAsync(_finding, cancellation);
            }

            string subject = string.Join('\n', [_finding.Passage, .. queries]);
            if (_window.MemoryCheck.IsChecked == true)
            {
                _window.StatusText.Text = "Looking in your library…";
                List<string> skip = [.. new[] { _window._documentItem?.ItemId, _window._article?.ItemId }.OfType<string>()];
                supports.AddRange(await Task.Run(
                    () => BlogSupportFinder.FromLibrary(LibraryStore.FromSettings(settings), subject, skip), cancellation));
                searched.Add($"your library ({supports.Count} found)");
            }

            if (web)
            {
                _window.StatusText.Text = "Searching the web…";
                var provider = _window.WebProviderCombo.SelectedItem is WebSearchProviderKind kind ? kind : WebSearchProviderKind.Both;
                IReadOnlyList<BlogSupport> pages = await (SupportFinderForTests ?? BlogSupportFinder.Create(settings))
                    .FromWebAsync(provider, queries, subject, cancellation);
                supports.AddRange(await Task.Run(() => BlogSupportFinder.MarkOwnPosts(LibraryStore.FromSettings(settings), pages), cancellation));
                searched.Add($"the web ({pages.Count} found) for: {string.Join("; ", queries)}");
            }

            string text = searched.Count == 0 ? "Nothing was searched." : "Searched " + string.Join(" and ", searched) + ".";
            return web ? text
                : text + (session.IsLocalOnly
                    ? " Not the web, because this article uses material for models on this computer only."
                    : " Not the web, because Web search is off for this session.");
        }

        private void Show(BlogHelp help, string searched)
        {
            Panel.Children.Clear();
            if (help.Answer.Length > 0)
            {
                Panel.Children.Add(_window.Line(help.Answer));
            }

            if (searched.Length > 0)
            {
                Panel.Children.Add(_window.Label(searched));
            }

            var cards = new List<Border>();
            foreach (BlogSolution solution in help.Solutions)
            {
                Border card = null!;
                card = _window.ChangeCard(solution.Change, SourceNote(solution), () =>
                {
                    // One solution is enough; the others are about text that is gone now.
                    foreach (Border other in cards.Where(c => c != card))
                    {
                        other.Visibility = Visibility.Collapsed;
                    }

                    if (solution.Support?.Source is { } source && _window._sources.TryAdd(source))
                    {
                        _window.RefreshSourceUi();
                        _window.PushSourcesToSession();
                        _window.StatusText.Text = $"\"{Shorten(source.Title, 60)}\" is now one of your sources, so the next check can read it.";
                    }
                });
                card.Margin = new Thickness(0, 8, 0, 4);
                cards.Add(card);
                Panel.Children.Add(card);
            }
        }

        private StackPanel SourceNote(BlogSolution solution)
        {
            var note = new StackPanel();
            if (solution.Support is not { } support)
            {
                note.Children.Add(_window.Label("Without a source."));
            }
            else
            {
                note.Children.Add(_window.Label($"Source: {support.Title} ({support.Where})"));
                if (solution.Quote.Length > 0)
                {
                    note.Children.Add(_window.Quote(solution.Quote));
                }

                if (support.Url is { } url)
                {
                    Button open = _window.SmallButton("Open source");
                    open.ToolTip = url;
                    open.HorizontalAlignment = HorizontalAlignment.Left;
                    open.Margin = new Thickness(0, 8, 0, 0);
                    open.Click += (_, _) =>
                    {
                        if (!ExternalLinks.TryOpen(url))
                        {
                            _window.StatusText.Text = "Folio cannot open this address: " + url;
                        }
                    };
                    note.Children.Add(open);
                }
            }

            if (solution.Warning.Length > 0)
            {
                note.Children.Add(_window.Line(solution.Warning, bold: true));
            }

            return note;
        }
    }
}
