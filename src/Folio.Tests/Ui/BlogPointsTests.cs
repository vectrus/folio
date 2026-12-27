using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Ui;

/// <summary>The open points of an article, one at a time. Every model and every search is a fake.</summary>
public sealed class BlogPointsTests : IDisposable
{
    private const string Draft =
        "# Lamp\n\nThe lamp uses 5 watts.\n\nEpictetus laughed at lamps. I bought it once.\n\n## Vragen aan Julius\n\n- Waar kocht je de lamp?\n- Was hij duur?";

    private readonly string _root = WpfTestHost.TempFolder("Folio-blogpoints-");
    private readonly Queue<string> _answers = new();
    private readonly List<string> _prompts = [];
    private readonly List<string> _downloads = [];

    public BlogPointsTests()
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
        BlogWindow.SupportFinderForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Points_AreHandledOneAtATime_UntilNoneAreOpen() => Run(async window =>
    {
        Assert.Equal("Open points (2)", window.PointsTab.Header);
        window.AddSourceForTests(new SessionSource("Lamp data", SessionSourceKind.Text, "This lamp uses 7 watts."));
        _answers.Enqueue("<finding><passage>The lamp uses 5 watts.</passage><problem>It is 7.</problem><basis>S1</basis><basis_quote>uses 7 watts</basis_quote><suggestion>The lamp uses 7 watts.</suggestion></finding>");
        await window.RunChecksAsync(BlogCheckKind.Facts);
        Select(window, "I bought it once.");
        window.AddPointButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(window.NewPointPassage.IsChecked);
        window.NewPointBox.Text = "Say when.";
        Press(window.AddPointPanel, "Add");
        Assert.Equal("4 open, 0 done", window.PointsCount.Text);

        // The first question: an answer that goes into the text, on accept only.
        Assert.Contains("Point 1 of 4 open", Texts(window.PointCard));
        Press(window.PointCard, "Work my answer into the text");
        Assert.Empty(_prompts.Skip(1));
        Boxes(window.PointCard).Single(b => !b.IsReadOnly).Text = "In Utrecht.";
        _answers.Enqueue("<answer>Hier past het.</answer><solution><why>answer</why><source>none</source><source_quote></source_quote><old>I bought it once.</old><new>I bought it once, in Utrecht.</new></solution>");
        Press(window.PointCard, "Work my answer into the text");
        await BlogRewriteTests.Idle(window);
        Assert.Contains("## What the author says about it", _prompts[^1]);
        Assert.Contains("In Utrecht.", _prompts[^1]);
        Assert.Equal(Draft, window.DraftBox.Text);
        Press(window.PointCard, "Accept");
        Assert.Contains("I bought it once, in Utrecht.", window.DraftBox.Text);
        Assert.Equal("3 open, 1 done", window.PointsCount.Text);

        // Its question can leave the article, and the next one follows.
        Press(window.PointCard, "Take the question out of the article");
        Assert.DoesNotContain("Waar kocht", window.DraftBox.Text);
        Press(window.PointCard, "Next point");
        Assert.Contains("Was hij duur?", Texts(window.PointCard));
        Assert.Equal("Was hij duur?", window.DraftBox.SelectedText);
        Press(window.PointCard, "Set aside");
        Press(window.PointCard, "Next point");

        // The remark: its suggestion, shown under Checks as solved as well.
        Assert.Equal("The lamp uses 5 watts.", window.DraftBox.SelectedText);
        Press(window.PointCard, "Accept");
        Assert.Contains(Texts(window.ChecksPanel), t => t.StartsWith("Solved."));
        Press(window.PointCard, "Next point");
        Assert.Contains("Say when.", Texts(window.PointCard));
        Boxes(window.PointCard).Single(b => !b.IsReadOnly).Text = "In 1998.";
        Press(window.PointCard, "Only save my answer");

        Assert.Equal("0 open, 4 done", window.PointsCount.Text);
        Assert.Contains("No open points left", Texts(window.PointsEnd));
        Assert.Contains(Texts(window.PointsEnd), t => t.StartsWith("2 solved, 1 answered, 1 set aside."));
        Press(window.PointsEnd, "Take it out of the article");
        Assert.Equal("# Lamp\n\nThe lamp uses 7 watts.\n\nEpictetus laughed at lamps. I bought it once, in Utrecht.", window.DraftBox.Text.TrimEnd());

        Press(window.PointCard, "Open again");
        Assert.Equal("Open points (1)", window.PointsTab.Header);
        Assert.Equal("In 1998.", Boxes(window.PointCard).Single(b => !b.IsReadOnly).Text);
    });

    [Fact]
    public void AnUndoneChange_OpensThePointAgain_AndAnEditedOneDoesNot()
    {
        BlogPostService session = Session();
        OpenPoint point = session.AddPoint("Say when.", "I bought it once.");
        var change = new BlogChange("I bought it once.", "I bought it once. That was in the summer of 1998, on a rainy day.", "", "") { Point = point };
        session.Settle(change);
        session.SetDraft(Draft.Replace(change.Old, change.New.Replace("rainy", "sunny")));
        session.SyncPoints();
        Assert.Equal(OpenPointState.Solved, point.State);
        session.SetDraft(Draft);
        session.SyncPoints();
        Assert.Equal(OpenPointState.Open, point.State);
        BlogPostService.Decide(point, OpenPointState.Solved, "You solved this yourself.");
        session.SyncPoints();
        Assert.Equal(OpenPointState.Solved, point.State);

        // A question that the person deletes is done; it returns with an undo.
        OpenPoint question = session.Points.Single(p => p.Text == "Was hij duur?");
        session.SetDraft(Draft.Replace("- Was hij duur?", ""));
        session.SyncPoints();
        Assert.Equal(OpenPointState.Solved, question.State);
        session.SetDraft(Draft);
        session.SyncPoints();
        Assert.Equal(OpenPointState.Open, question.State);
    }

    [Fact]
    public async Task ACheckThatRunsAgain_KeepsWhatThePersonDecided()
    {
        BlogPostService session = Session();
        var basis = new BlogCheckBasis([new BlogBasisText("S1", "Data", "uses 7 watts")]);
        string Remark(string passage) => $"<finding><passage>{passage}</passage><problem>Why?</problem><basis>S1</basis><basis_quote>uses 7 watts</basis_quote></finding>";
        _answers.Enqueue(Remark("The lamp uses 5 watts.") + Remark("I bought it once."));
        await session.RunCheckAsync(BlogCheckKind.Style, basis);
        OpenPoint aside = session.Points.Single(p => p.Passage.StartsWith("The lamp"));
        OpenPoint open = session.Points.Single(p => p.Passage.StartsWith("I bought"));
        session.Dismiss(aside.Finding!);
        _answers.Enqueue(Remark("The lamp uses 5 watts."));
        await session.RunCheckAsync(BlogCheckKind.Style, basis);
        Assert.Equal(OpenPointState.SetAside, aside.State);
        Assert.Equal(OpenPointState.Solved, open.State);
        _answers.Enqueue(Remark("I bought it once."));
        await session.RunCheckAsync(BlogCheckKind.Style, basis);
        Assert.Equal(OpenPointState.Open, open.State);
        Assert.Equal(2, session.Points.Count(p => p.Kind == OpenPointKind.Remark));
    }

    [Fact]
    public void Research_UsesTheWebAndOldBooks_AndAlwaysLeavesAWayForward() => Run(async window =>
    {
        var searches = new List<string>();
        bool webWorks = false;
        BlogWindow.SupportFinderForTests = new BlogSupportFinder(
            (_, queries, _) =>
            {
                searches.Add(string.Join("|", queries));
                return Task.FromResult(new WebSearchResult([], "", "", webWorks ? [] : ["Brave: no key"]));
            },
            (_, _) => Task.FromResult<string?>(null),
            [Books()]);
        Select(window, "Epictetus laughed at lamps.");
        window.AddPointButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.NewPointBox.Text = "Where does he say this?";
        Press(window.AddPointPanel, "Add");
        Press(window.PointList, 2);
        Assert.Equal("Epictetus laughed at lamps.", window.DraftBox.SelectedText);

        // Web search is off: only the library, and the offer to search further.
        window.WebSearchCheck.IsChecked = false;
        _answers.Enqueue("<answer>Nothing found.</answer>");
        Press(window.PointCard, "Find a source or solution");
        await BlogRewriteTests.Idle(window);
        Assert.Empty(searches);
        Assert.Contains(Texts(window.PointCard), t => t.Contains("Not the web, because Web search is off"));

        _answers.Enqueue("<query>Epictetus lamp j.doe@example.org +31 6 12345678</query><book>Epictetus | Discourses | iron lamp thief</book>");
        _answers.Enqueue("<answer>Found it.</answer><solution><why>source</why><source>G1</source><source_quote>a thief stole my iron lamp</source_quote><new>Epictetus lost a lamp to [a thief](https://www.gutenberg.org/ebooks/2).</new></solution>" +
                         "<solution><why>careful</why><source>none</source><source_quote></source_quote><new>Someone laughed at lamps.</new></solution>");
        Press(window.PointCard, "Search the web and older books too");
        await BlogRewriteTests.Idle(window);
        Assert.Equal(["Epictetus lamp"], searches);
        string prompt = _prompts[^1];
        Assert.Matches(@"a thief stole\s+my iron lamp, he said", prompt);
        Assert.Contains("translated by George Long, eBook 2, Project Gutenberg", prompt);
        List<string> shown = Texts(window.PointCard);
        Assert.Contains(shown, t => t.Contains("the web (did not work: Brave: no key)") && t.Contains("Project Gutenberg (1 found)"));
        Assert.Contains(Books().RightsNote, shown);
        Assert.DoesNotContain(shown, t => t.Contains("cannot find"));

        // Other search words of the person go out as they are, without a question to a model.
        webWorks = true;
        Boxes(window.PointCard).Last(b => !b.IsReadOnly).Text = "stoic lamp; Discourses";
        _answers.Enqueue(_replyWithBook);
        Press(window.PointCard, "Search again");
        await BlogRewriteTests.Idle(window);
        Assert.Equal("stoic lamp|Discourses", searches[^1]);
        Assert.Equal(1, _downloads.Count(d => d.EndsWith(".gz")));
        Assert.Equal(1, _downloads.Count(d => d.EndsWith("pg2.txt")));

        Press(window.PointCard, "Accept");
        OpenPoint point = window.SessionForTests!.Points.Single(p => p.Kind == OpenPointKind.Own);
        Assert.Equal(OpenPointState.Solved, point.State);
        Assert.Equal("Discourses, Epictetus", point.SourceTitle);
        Assert.Contains(window.SourceList.Items.Cast<SessionSource>(), s => s.Url == "https://www.gutenberg.org/ebooks/2");
        string version = window.SessionForTests.BuildNewVersionUserPrompt();
        Assert.Contains("Source: Discourses, Epictetus https://www.gutenberg.org/ebooks/2: \"a thief stole my iron lamp\"", version);
        Assert.Contains("### P1: Question from the draft", version);

        // Removal is always possible, and an undo opens the point again.
        window.DraftBox.Undo();
        Press(window.PointCard, "Next point");
        Press(window.PointList, 2);
        Assert.Contains(Texts(window.PointCard), t => t.StartsWith("Open again"));
        Press(window.PointCard, "Remove the passage");
        Assert.DoesNotContain("Epictetus", window.DraftBox.Text);
        Assert.Equal(OpenPointState.Solved, point.State);
    });

    private readonly string _replyWithBook =
        "<answer>Yes.</answer><solution><why>source</why><source>G1</source><source_quote>a thief stole my iron lamp</source_quote><new>Epictetus lost [a lamp](https://www.gutenberg.org/ebooks/2).</new></solution>";

    [Fact]
    public void Points_AreSavedWithTheArticle_ButNotWhenTheyMayNotLeaveTheirProject()
    {
        LibraryItemRef article = null!;
        Run(async window =>
        {
            await Task.CompletedTask;
            OpenPoint point = window.SessionForTests!.AddPoint("Say when.", "I bought it once.");
            window.SetBusyForTests(false);
            window.SaveArticleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            article = Assert.Single(LibraryStore.FromSettings().ListProjects().SelectMany(p => p.Items.Select(i => new LibraryItemRef(p.Id, i.Id))));
            // Later decisions are saved too, without another save of the text.
            Press(window.PointList, 2);
            Press(window.PointCard, "Set aside");
            Assert.Equal(OpenPointState.SetAside, point.State);
        });
        var store = LibraryStore.FromSettings();
        Assert.Equal(3, new OpenPointStore(store).Load(article.ItemId).Count);
        Reopen(store, article, window =>
        {
            Assert.Equal("2 open, 1 done", window.PointsCount.Text);
            Assert.Contains(window.SessionForTests!.Points, p => p is { Text: "Say when.", State: OpenPointState.SetAside, Kind: OpenPointKind.Own });
        });
        File.WriteAllText(Directory.GetFiles(_root, "*.points.json", SearchOption.AllDirectories).Single(), "{ broken");
        Reopen(store, article, window => Assert.Equal("2 open, 0 done", window.PointsCount.Text));

        string text = LocalOnlyText.Label("A private note.");
        BlogArticleFlowTests.RunWithDispatcher(async () =>
        {
            var window = Open(new BlogWindow("Lamp", Draft + "\n\n" + text, _ => { }));
            await window.EditDocumentAsync();
            Assert.True(window.SessionForTests!.IsLocalOnly);
            Assert.Equal(Visibility.Visible, window.PointsNote.Visibility);
            window.SaveArticleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Single(Directory.GetFiles(_root, "*.points.json", SearchOption.AllDirectories));
            window.Close();
        });
    }

    [Fact]
    public void ANewVersion_SaysWhatIsStillOpen_AndUndoOpensItsPointsAgain() => Run(async window =>
    {
        window.SessionForTests!.AddPoint("Fewer watts.", "The lamp uses 5 watts.");
        window.SessionForTests.AddPoint("Not really solved.", "I bought it once.");
        _answers.Enqueue("<article>" + Draft.Replace("5 watts", "few watts").Replace("- Waar kocht je de lamp?\n- Was hij duur?", "") +
                         "</article><report>Done.</report><solved>P3, P4, P99</solved>");
        await window.WriteNewVersionAsync();
        Assert.DoesNotContain("<solved>", window.VersionForTests!.Article);
        Assert.Equal(["Waar kocht je de lamp?", "Was hij duur?", "Not really solved."],
            window.SessionForTests.OpenAfter(window.VersionForTests).Select(p => p.Text));
        Assert.Contains("3 points are still open in this version:", Texts(window.NewVersionPanel));
        Press(window.NewVersionPanel, "Use this version");
        // The writer dropped two questions without an answer. They do not count as solved.
        Assert.Equal("3 open, 1 done", window.PointsCount.Text);
        Press(window.NewVersionPanel, "Go through the open points");
        Assert.True(window.PointsTab.IsSelected);
        Press(window.NewVersionPanel, "Put my earlier text back");
        Assert.Equal("4 open, 0 done", window.PointsCount.Text);
    });

    // ---- Project Gutenberg ----

    [Fact]
    public async Task Books_AreFoundInTheCatalogue_AndReadFromAMirror()
    {
        GutenbergLibrary library = Books();
        IReadOnlyList<BookHit> found = await library.SearchAsync(new([new BookWish("Epictetus", "The Discourses", "")], [], "nl"), 3, default);
        Assert.Equal(["2", "3"], found.Select(b => b.Id));
        Assert.Empty(await library.SearchAsync(new([], ["quantum gravity strings"], "nl"), 3, default));
        Assert.Equal("4", Assert.Single(await library.SearchAsync(new([], ["eigen haard lampen"], "nl"), 3, default)).Id);

        BookText text = (await library.ReadAsync(found[0], default))!;
        Assert.Equal(("Epictetus", "George Long"), (text.Author, text.Translator));
        Assert.StartsWith("PREFACE", text.Body);
        Assert.Contains("a thief stole\nmy iron lamp, he said", text.Body);
        Assert.DoesNotContain("license", text.Body, StringComparison.OrdinalIgnoreCase);
        // The author of this one still holds the rights.
        Assert.Null(await library.ReadAsync(found[1], default));
        Assert.All(_downloads.Where(d => d.EndsWith(".txt")), d => Assert.DoesNotContain("www.gutenberg.org", d));
        Assert.Contains(_downloads, d => d.StartsWith("https://mirror.cs.odu.edu/"));

        // An old catalogue is better than none.
        string file = Directory.GetFiles(_root, "pg_catalog.csv.gz", SearchOption.AllDirectories).Single();
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-60));
        var offline = new GutenbergLibrary(Path.GetDirectoryName(file)!, (_, _) => throw new System.Net.Http.HttpRequestException("offline"), TimeSpan.Zero);
        Assert.NotEmpty(await offline.SearchAsync(new([new BookWish("Epictetus", "Discourses", "")], [], "en"), 3, default));
        Assert.NotNull(await offline.ReadAsync(found[0], default));
    }

    [Theory]
    [InlineData("# A\n\nB.\n\n## Questions for Julius\n\n- One?\n- Two?", "One?", "# A\n\nB.\n\n## Questions for Julius\n\n- Two?")]
    [InlineData("# A\n\nB.\n\n## Questions for Julius\n\n- One?\n", "One?", "# A\n\nB.\n\n")]
    [InlineData("# A\r\n\r\n## Questions for Julius\r\n\r\n- One?\r\n\r\n## Notes\r\n\r\nN.", "One?", "# A\r\n\r\n## Notes\r\n\r\nN.")]
    [InlineData("# A\n\nOne?", "One?", null)]
    public void AQuestionLeavesTheArticle_WithItsHeadingWhenItWasTheLast(string article, string question, string? expected) =>
        Assert.Equal(expected, BlogReplyParser.QuestionPlace(article, question) is var (start, length) ? article.Remove(start, length) : null);

    private GutenbergLibrary Books() => new(Path.Combine(_root, "gutenberg-test"), (address, _) =>
    {
        _downloads.Add(address);
        if (address.EndsWith(".gz"))
        {
            using var packed = new MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress))
            {
                gzip.Write(System.Text.Encoding.UTF8.GetBytes(
                    "Text#,Type,Issued,Title,Language,Authors,Subjects,LoCC,Bookshelves\r\n" +
                    "1,Sound,2001-01-01,Discourses,en,\"Epictetus, 56-120\",Stoics,B,\r\n" +
                    "2,Text,2001-01-01,Discourses,en,\"Epictetus, 56-120; Long, George, 1800-1879 [Translator]\",Stoics; Ethics,B,\r\n" +
                    "3,Text,2001-01-01,\"The \"\"Discourses\"\"\r\nof Epictetus, with notes and a very long commentary\",en,\"Epictetus, 56-120\",Stoics,B,\r\n" +
                    "4,Text,2001-01-01,\"Eigen Haard, over lampen\",nl,\"Jansen, P.\",Lampen,B,\r\n"));
            }

            return Task.FromResult(packed.ToArray());
        }

        if (address.Contains("pglaf") && address.EndsWith("pg3.txt"))
        {
            throw new System.Net.Http.HttpRequestException("404");
        }

        string rights = address.EndsWith("pg3.txt") ? "This is a COPYRIGHTED Project Gutenberg eBook. " : "";
        return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(
            $"\uFEFFThe Project Gutenberg eBook of Discourses\r\n{rights}This ebook is for the use of anyone anywhere in the United States.\r\n\r\nTitle: Discourses\r\nAuthor: Epictetus\r\nTranslator: George Long\r\n\r\n" +
            "*** START OF THE PROJECT GUTENBERG EBOOK DISCOURSES ***\r\n\r\nPREFACE\r\n\r\n" + new string('p', 5000) + "\r\n\r\n" + new string('q', 5000) +
            "\r\n\r\nYesterday _a thief stole\r\nmy iron lamp_, he said.\r\n\r\n*** END OF THE PROJECT GUTENBERG EBOOK DISCOURSES ***\r\n\r\nFull license"));
    }, TimeSpan.Zero);

    private BlogPostService Session()
    {
        var session = new BlogPostService(AppSettings.Load(), "Lamp", Draft, factory: (_, _) => new Fake(this));
        session.StartFromDocument();
        session.SyncPoints();
        return session;
    }

    private static BlogWindow Open(BlogWindow window)
    {
        (window.Width, window.Height, window.Left, window.Top) = (1300, 850, -6000, 0);
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Show();
        return window;
    }

    private static void Reopen(LibraryStore store, LibraryItemRef article, Action<BlogWindow> test) => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        var window = Open(new BlogWindow("Else", "# Else", _ => { }));
        window.Prefill(ArticleInput.FromDocument("Lamp", store.ReadItemMarkdown(article.ProjectId, article.ItemId)), article);
        await window.EditDocumentAsync();
        test(window);
        window.Close();
    });

    private static void Run(Func<BlogWindow, Task> test) => BlogRewriteTests.Run(test, Draft);

    private static void Select(BlogWindow window, string passage) =>
        window.DraftBox.Select(window.DraftBox.Text.IndexOf(passage, StringComparison.Ordinal), passage.Length);

    private static void Press(DependencyObject parent, string content) =>
        BlogRewriteTests.Find(parent).First(b => b.Content as string == content).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Press(DependencyObject parent, int row) =>
        BlogRewriteTests.Find(parent).ElementAt(row).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static IEnumerable<DependencyObject> Tree(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().Where(c => c is not TextElement and not FlowDocument)
            .SelectMany(c => Tree(c).Prepend(c));

    private static IEnumerable<TextBox> Boxes(DependencyObject parent) => Tree(parent).OfType<TextBox>();

    private static List<string> Texts(DependencyObject parent) =>
        [.. Tree(parent).OfType<TextBlock>().Select(t => t.Text), .. Boxes(parent).Select(t => t.Text)];

    private sealed class Fake(BlogPointsTests owner) : IAiClient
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
