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

    private static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program holds the clipboard.
            return false;
        }
    }

    /// <summary>The button at an open point, and what it found. The Checks tab and the Open points tab use the same one.</summary>
    private sealed class HelpPanel
    {
        private readonly BlogWindow _window;
        private readonly OpenPoint _point;
        private readonly BlogFinding _finding;
        private readonly BlogCheckKind _kind;
        private readonly Func<string>? _said;
        private readonly bool _searches;
        private IReadOnlyList<string> _queries = [];
        private IReadOnlyList<BookWish> _books = [];
        private bool _webToo;

        /// <param name="said">What the person typed at the point. Null where there is no box for it.</param>
        public HelpPanel(BlogWindow window, OpenPoint point, Func<string>? said = null)
        {
            _window = window;
            _point = point;
            _finding = point.AsFinding();
            _kind = point.Check ?? BlogCheckKind.Thinking;
            _said = said;
            // A remark about style or morals is not solved with a source.
            _searches = _kind == BlogCheckKind.Facts || point.Kind != OpenPointKind.Remark;
            Button = window.SmallButton(_searches ? "Find a source or solution" : "Help me solve this");
            Button.ToolTip = _searches
                ? "Looks in your library and, when Web search is on, on the web and in older books. The writer then proposes ways to solve this. Your article changes only when you accept one."
                : "The writer proposes ways to solve this. Your article changes only when you accept one.";
            Button.Click += async (_, _) => await FindAsync(_searches);
        }

        public Button Button { get; }

        public StackPanel Panel { get; } = new();

        /// <summary>Works what the person typed into the text, without a search.</summary>
        public Task UseAnswerAsync() => FindAsync(search: false);

        private async Task FindAsync(bool search, IReadOnlyList<string>? ownWords = null)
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
                if (search)
                {
                    searched = await SearchAsync(session, settings, supports, ownWords, cancellation);
                }

                window.StatusText.Text = $"{session.ModelALabel} is working on a solution…";
                Show(await session.SolveAsync(_finding, _kind, supports, cancellation, _point, _said?.Invoke() ?? string.Empty), searched);
                window.StatusText.Text = "Your text changes only when you accept a solution.";
            });
            Button.IsEnabled = true;
        }

        private async Task<string> SearchAsync(
            BlogPostService session,
            AppSettings settings,
            List<BlogSupport> supports,
            IReadOnlyList<string>? ownWords,
            CancellationToken cancellation)
        {
            var searched = new List<string>();
            bool web = (_webToo || _window.WebSearchCheck.IsChecked == true) && !session.IsLocalOnly;
            if (ownWords is not null)
            {
                _queries = ownWords;
            }
            else if (web)
            {
                _window.StatusText.Text = "Choosing search words…";
                (_queries, _books) = await session.SuggestQueriesAsync(_finding, cancellation);
            }

            string subject = string.Join('\n', [_finding.Passage, _finding.Passage.Length == 0 ? _finding.Problem : string.Empty, .. _queries]);
            if (_window.MemoryCheck.IsChecked == true)
            {
                _window.StatusText.Text = "Looking in your library…";
                List<string> skip = [.. new[] { _window._documentItem?.ItemId, _window._article?.ItemId }.OfType<string>()];
                supports.AddRange(await Task.Run(
                    () => BlogSupportFinder.FromLibrary(LibraryStore.FromSettings(settings), subject, skip), cancellation));
                searched.Add($"your library ({supports.Count} found)");
            }

            if (web && _queries.Count > 0)
            {
                BlogSupportFinder finder = SupportFinderForTests ?? BlogSupportFinder.Create(settings);
                var provider = _window.WebProviderCombo.SelectedItem is WebSearchProviderKind kind ? kind : WebSearchProviderKind.Both;
                _window.StatusText.Text = "Searching the web…";
                // With Books as the choice, the person wants no web pages.
                if (provider != WebSearchProviderKind.Books)
                {
                    await Look("the web", async () =>
                    {
                        IReadOnlyList<BlogSupport> pages = await finder.FromWebAsync(provider, _queries, subject, cancellation);
                        return await Task.Run(() => BlogSupportFinder.MarkOwnPosts(LibraryStore.FromSettings(settings), pages), cancellation);
                    });
                }

                var (books, places) = await finder.FromBooksAsync(
                    new BookSearch(_books, _queries, _window.SelectedLanguage), status => _window.StatusText.Text = status, cancellation);
                supports.AddRange(books);
                searched.AddRange(places.Select(p => p.Problem.Length > 0
                    ? $"{p.Name} (did not work: {p.Problem})"
                    : $"{p.Name} ({p.Books.Count} found)"));
            }

            string text = (searched.Count == 0 ? "Nothing was searched." : "Searched " + string.Join(", ", searched) + ".") +
                          (web && _queries.Count > 0 ? " Search words: " + string.Join("; ", _queries) + "." : string.Empty);
            return web ? text
                : text + (session.IsLocalOnly
                    ? " Not the web, because this article uses material for models on this computer only."
                    : " Not the web, because Web search is off for this session.");

            // One place that does not answer must not stop the help from the others.
            async Task Look(string where, Func<Task<IReadOnlyList<BlogSupport>>> find)
            {
                try
                {
                    IReadOnlyList<BlogSupport> found = await find();
                    supports.AddRange(found);
                    searched.Add($"{where} ({found.Count} found)");
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    CrashLog.Write("BlogWindow.HelpPanel", ex);
                    searched.Add($"{where} (did not work: {ex.Message.TrimEnd('.')})");
                }
            }
        }

        public void Show(BlogHelp help, string searched)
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
            foreach (BlogSolution solution in help.Solutions.Where(s => s.Change.State != BlogChangeState.Rejected))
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

            AddOtherWays();
        }

        /// <summary>What the person can still do when nothing here fits.</summary>
        private void AddOtherWays()
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (_searches)
            {
                Panel.Children.Add(_window.Label("Nothing that fits? Search with other words, separated by a semicolon."));
                var words = new TextBox { Text = string.Join("; ", _queries), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(words, "Search words");
                Panel.Children.Add(words);
                async Task Again()
                {
                    string[] own = words.Text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    await FindAsync(search: true, own.Length > 0 ? own.Take(4).ToList() : null);
                }

                Button again = _window.SmallButton("Search again");
                again.Click += async (_, _) => await Again();
                buttons.Children.Add(again);
                if (!_webToo && _window.WebSearchCheck.IsChecked != true && _window._session is { IsLocalOnly: false })
                {
                    Button web = _window.SmallButton("Search the web and older books too");
                    web.ToolTip = "Only for this point. The search words go to the search services.";
                    web.Click += async (_, _) =>
                    {
                        if (!_window._busy)
                        {
                            _webToo = true;
                        }

                        await Again();
                    };
                    buttons.Children.Add(web);
                }
            }

            if (_said is null)
            {
                Button more = _window.SmallButton("More ways under Open points");
                more.ToolTip = "Give your own answer, remove the passage, or set this aside.";
                more.Click += (_, _) => _window.GoToPoint(_point);
                buttons.Children.Add(more);
            }
            else
            {
                Panel.Children.Add(_window.Label(
                    "You can also type what you know above and choose Work my answer into the text" +
                    (_finding.Passage.Length > 0 ? ", or remove the passage." : ", or set this aside.")));
            }

            Panel.Children.Add(buttons);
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

                if (support.Rights.Length > 0)
                {
                    note.Children.Add(_window.Label(support.Rights));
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
                            _window.StatusText.Text = TryCopy(url)
                                ? "Folio opens web addresses only. This one is on the clipboard now, so you can paste it elsewhere: " + url
                                : "Folio opens web addresses only. Select and copy this one yourself: " + url;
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
