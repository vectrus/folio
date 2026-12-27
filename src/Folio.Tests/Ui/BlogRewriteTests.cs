using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Ui;

/// <summary>Five versions of one passage, the right-click menu, and the redraw after a change. Every model is a fake.</summary>
public sealed class BlogRewriteTests : IDisposable
{
    private const string Text = "# Lamp\n\nI like it.\n\nThe lamp is on.\n\nI like it.";
    private const string Five =
        "<version>One.</version><version>Two.</version><version>Three.</version><version>Four.</version><version>Five.</version>";

    private readonly string _root = WpfTestHost.TempFolder("Folio-blogrewrite-");
    private readonly Queue<string> _answers = new();
    private readonly List<string> _prompts = [];

    public BlogRewriteTests()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.SetApiKey(AiProvider.Anthropic, "test-key");
        settings.Save();
        BlogWindow.ClientFactoryForTests = (_, _) => new Fake(this);
        BlogWindow.CloseAnswerForTests = MessageBoxResult.No;
    }

    public void Dispose()
    {
        BlogWindow.ClientFactoryForTests = null;
        BlogWindow.CloseAnswerForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void ProposedChange_GivesFiveVersions_AndTheTextChangesOnlyAfterUse() => Run(async window =>
    {
        _answers.Enqueue("Try this.\n<change><why>plain</why><old>The lamp is on.</old><new>The lamp burns.</new></change>");
        window.UserInput.Text = "Plainer?";
        await window.AskAsync(askA: true, askB: false);
        _answers.Enqueue(Five);
        Click(window, "5 other versions");
        await Idle(window);
        Assert.Equal(Text, window.DraftBox.Text);
        Assert.Equal(5, Buttons(window).Count(b => b.Content as string == "Use this"));
        Assert.Contains("The lamp burns.", _prompts[1]);

        Buttons(window).Where(b => b.Content as string == "Use this").ElementAt(1).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Contains("Two.", window.DraftBox.Text);
        Assert.DoesNotContain("The lamp is on.", window.DraftBox.Text);
        // Another version replaces the one that is there now.
        Buttons(window).Where(b => b.Content as string == "Use this").ElementAt(3).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Contains("Four.", window.DraftBox.Text);
        Assert.DoesNotContain("Two.", window.DraftBox.Text);
        window.DraftBox.Undo();
        window.DraftBox.Undo();
        Assert.Equal(Text, window.DraftBox.Text);
        Assert.Null(window.UseVersion(Assert.Single(window.SessionForTests!.Changes), "Again."));
        Assert.Contains("Again.", window.DraftBox.Text);

        _answers.Enqueue("<version>Two.</version><version>Six.</version>");
        Click(window, "5 more");
        await Idle(window);
        Assert.Contains("Versions that the author has seen already", _prompts[2]);
        Assert.Single(Buttons(window), b => b.Content as string == "Use this");
    });

    [Fact]
    public void RightClickRewrite_ChangesTheSelectedPlace_AlsoWhenTheTextOccursTwice() => Run(async window =>
    {
        window.DraftBox.Select(Text.LastIndexOf("I like it.", StringComparison.Ordinal) - 1, 11);
        _answers.Enqueue(Five);
        await window.RewriteSelectionAsync();
        Assert.Equal(Text, window.DraftBox.Text);
        Assert.Empty(window.SessionForTests!.Changes);
        Click(window, "Use this");
        Assert.Equal("# Lamp\n\nI like it.\n\nThe lamp is on.\n\nOne.", window.DraftBox.Text);
        Assert.Single(window.SessionForTests.Changes);
    });

    [Fact]
    public void AnAnswerWithoutVersions_ChangesNothing_AndLeavesNoEmptyCard()
    {
        Assert.Equal(["B"], BlogReplyParser.Versions("<version> A </version><version>B</version><version>B</version>", ["A"]));
        var session = new BlogPostService(AppSettings.Load(), "Lamp", Text, factory: (_, _) => new Fake(this));
        session.StartFromDocument();
        _answers.Enqueue("Sorry.");
        Assert.ThrowsAsync<InvalidOperationException>(() => session.RewriteAsync(new BlogChange("I like it.", "", "", ""), 5, [])).GetAwaiter().GetResult();
        Assert.Equal(Text, session.Draft);
    }

    [Fact]
    public void RightClickMenu_NeedsASelection_AndDiscussKeepsIt() => Run(async window =>
    {
        ContextMenu menu = window.DraftBox.ContextMenu;
        window.DraftBox.Select(0, 0);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.False(window.RewritePassageItem.IsEnabled);
        window.DraftBox.Select(Text.IndexOf("The lamp", StringComparison.Ordinal), 15);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.True(window.RewritePassageItem.IsEnabled);
        window.WorkTabs.SelectedIndex = 1;
        window.DiscussPassageItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(0, window.WorkTabs.SelectedIndex);
        window.UserInput.Text = "Is this true?";
        _answers.Enqueue("Yes.");
        await window.AskAsync(askA: true, askB: false);
        Assert.Contains("The message is about this passage.", _prompts[0]);
        Assert.Equal(Text, window.DraftBox.Text);
    });

    [Fact]
    public void ARemark_FindsASource_AndAcceptingItAddsThatSource() => Run(async window =>
    {
        var store = LibraryStore.FromSettings();
        store.AddMarkdownItem(store.CreateProject("Reading").Id, "Lamp history", "The lamp was lit in 1880, says the lamp museum.", LibraryItemKind.Source);
        BlogWindow.SupportFinderForTests = new BlogSupportFinder(
            (_, queries, _) =>
            {
                Assert.Equal(["lamp museum"], queries);
                return Task.FromResult(new WebSearchResult(
                    [new WebSearchHit("Lamp museum", "https://example.org/lamp", "About lamps.", "t"), new WebSearchHit("Broken", "https://example.org/broken", "Snippet.", "t"), new WebSearchHit("Wall", "https://example.org/wall", "Behind a wall.", "t")],
                    "", "", []));
            },
            (url, _) => url.EndsWith("lamp") ? Task.FromResult<string?>("The lamp is on every night. " + new string('x', 400))
                : url.EndsWith("wall") ? Task.FromResult<string?>("Log in to read this.")
                : throw new System.Net.Http.HttpRequestException("no"));
        try
        {
            _answers.Enqueue("<finding><passage>The lamp is on.</passage><problem>No real source.</problem><basis>none</basis><basis_quote></basis_quote></finding>");
            window.AddSourceForTests(new SessionSource("Notes", SessionSourceKind.Text, "Something else."));
            await window.RunChecksAsync([BlogCheckKind.Facts]);
            _answers.Enqueue("<query>lamp museum</query>");
            _answers.Enqueue("<answer>The museum says so.</answer>" +
                "<solution><why>source</why><source>W1</source><source_quote>on every night</source_quote><new>The lamp is on [every night](https://example.org/lamp).</new></solution>" +
                "<solution><why>invented</why><source>L1</source><source_quote>not there</source_quote><new>The lamp is old, see https://invented.example/x.</new></solution>" +
                "<solution><why>careful</why><source>none</source><source_quote></source_quote><new>I think the lamp is on.</new></solution>");
            Find(window.ChecksPanel).First(b => b.Content as string == "Find a source or solution").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle(window);

            Assert.Contains("1880", _prompts[2]);
            Assert.Contains("on every night", _prompts[2]);
            Assert.Contains("Folio did not read the page", _prompts[2]);
            Assert.Contains("Behind a wall.", _prompts[2]);
            Assert.DoesNotContain("Log in to read this.", _prompts[2]);
            Assert.Equal(Text, window.DraftBox.Text);
            List<Button> accepts = Find(window.ChecksPanel).Where(b => b.Content as string == "Accept").ToList();
            Assert.Equal(3, accepts.Count);
            Assert.DoesNotContain(window.SessionForTests!.Changes, c => c.New.Contains("invented.example"));
            accepts[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Contains("https://example.org/lamp", window.DraftBox.Text);
            Assert.Contains(window.SourceList.Items.Cast<SessionSource>(), s => s.Url == "https://example.org/lamp");
        }
        finally
        {
            BlogWindow.SupportFinderForTests = null;
        }
    });

    [Fact]
    public void AQuoteThatIsNotInTheSource_GetsAWarning()
    {
        BlogSupport support = new("L1", "Book", "The lamp was lit in 1880.", "your library", null);
        string Answer(string id, string quote) => $"<solution><why>x</why><source>{id}</source><source_quote>{quote}</source_quote><new>y</new></solution>";
        Assert.Equal("", BlogReplyParser.Solutions(Answer("L1", "lit in 1880"), [support])[0].Warning);
        Assert.Contains("cannot find", BlogReplyParser.Solutions(Answer("L1", "lit in 1990"), [support])[0].Warning);
        Assert.Contains("did not give", BlogReplyParser.Solutions(Answer("L9", "z"), [support])[0].Warning);
        Assert.Equal("", BlogReplyParser.Solutions(Answer("none", ""), [support])[0].Warning);
        Assert.Contains("needle word", BlogSupportFinder.Relevant(new string('a', 2400) + "\n\n" + new string('b', 2400) + "\n\nThe needle word.", "needle"));
    }

    [Fact]
    public void AfterAnAcceptedChange_TheArticleIsDrawnAsItsTextIs()
    {
        var random = new Random(5);
        string Words(int n) => string.Join(' ', Enumerable.Range(0, n).Select(_ => new string((char)('a' + random.Next(26)), random.Next(2, 11)))) + ".";
        Run(async window =>
        {
            await Task.CompletedTask;
            for (int step = 0; step < 10; step++)
            {
                List<string> lines = window.DraftBox.Text.Split('\n').Where(l => l.Length > 12).ToList();
                string old = lines[random.Next(lines.Count)];
                string text = step % 3 == 0 ? string.Empty : step % 3 == 1 ? Words(70) + "\n\n" + Words(30) : old + "\n- " + Words(12);
                window.DraftBox.ScrollToVerticalOffset(random.Next(2000));
                Settle();
                Assert.Null(window.Accept(new BlogChange(old, text, "", "")));
                Settle();
                double offset = window.DraftBox.VerticalOffset;
                byte[] drawn = Pixels(window.DraftBox);
                window.DraftBox.FontSize += 1;
                Settle();
                window.DraftBox.FontSize -= 1;
                Settle();
                window.DraftBox.ScrollToVerticalOffset(offset);
                Settle();
                byte[] fresh = Pixels(window.DraftBox);
                Assert.True(drawn.Zip(fresh).Count(p => Math.Abs(p.First - p.Second) > 40) < 400, $"Step {step} is drawn wrongly.");
            }
        }, string.Join("\n\n", Enumerable.Range(0, 30).Select(i => i % 5 == 0 ? "## Head " + i : Words(random.Next(10, 60)))));
    }

    internal static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    internal static byte[] Pixels(FrameworkElement element)
    {
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    internal static void Run(Func<BlogWindow, Task> test, string text = Text) => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        var window = new BlogWindow("Lamp", text, _ => { })
        {
            Width = 1300, Height = 850, Left = -6000, Top = 0, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.Show();
        await window.EditDocumentAsync();
        await test(window);
        window.Close();
    });

    internal static async Task Idle(BlogWindow window)
    {
        for (int i = 0; i < 200 && !window.UserInput.IsEnabled; i++)
        {
            await Task.Delay(20);
        }

        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Click(BlogWindow window, string content) =>
        Buttons(window).First(b => b.Content as string == content).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static List<Button> Buttons(BlogWindow window) => Find(window.TranscriptPanel).ToList();

    internal static IEnumerable<Button> Find(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is Button button ? [button] : Find(child));

    private sealed class Fake(BlogRewriteTests owner) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            owner._prompts.Add(userPrompt);
            return Task.FromResult(owner._answers.Dequeue());
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }
}
