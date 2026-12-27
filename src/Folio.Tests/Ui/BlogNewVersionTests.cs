using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ui;

/// <summary>A passage that occurs more than once or is gone, and a complete new version. Every model is a fake.</summary>
public sealed class BlogNewVersionTests : IDisposable
{
    private const string Twice = "# Lamp\n\nI like it.\n\nThe lamp is on.\n\nI like it.\n\nAnd again: I like it. Done.";
    private const string Draft =
        "# Lamp\n\nThe lamp uses 5 watts. See [the maker](https://example.org/lamp).\n\nI bought it once.\n\n## Vragen aan Julius\n\n- Waar kocht je de lamp?\n- Was hij duur?";

    private readonly string _root = WpfTestHost.TempFolder("Folio-blogversion-");
    private readonly Queue<string> _answers = new();
    private readonly List<string> _prompts = [];

    public BlogNewVersionTests()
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

    // ---- More than once ----

    [Fact]
    public void ChangeAll_ChangesEveryPlace_AndOneUndoBringsTheTextBack() => Run(async window =>
    {
        _answers.Enqueue("<change><why>warmer</why><old>I like it.</old><new>I like it. I love it.</new></change>");
        await Ask(window, "Warmer?");
        Press(window.TranscriptPanel, "Accept");
        Assert.Equal(Twice, window.DraftBox.Text);
        Assert.Equal(Visibility.Visible, window.PassageBar.Visibility);
        Assert.Contains("occurs 3 times", window.PassageBarText.Text);
        Assert.Equal("I like it.", window.DraftBox.SelectedText);

        Press(window.PassageBarButtons, "Change all 3");
        Assert.Equal(Twice.Replace("I like it.", "I like it. I love it."), window.DraftBox.Text);
        Assert.Equal(Visibility.Collapsed, window.PassageBar.Visibility);
        Assert.Equal(BlogChangeState.Accepted, Assert.Single(window.SessionForTests!.Changes).State);
        Assert.Contains(Texts(window.TranscriptPanel), t => t.StartsWith("Accepted in 3 places."));
        Assert.True(window.DraftBox.Undo());
        Assert.Equal(Twice, window.DraftBox.Text);
    }, Twice);

    [Fact]
    public void OneByOne_ShowsEachPlace_AndChangesOnlyWhereThePersonSaysYes() => Run(async window =>
    {
        await Task.CompletedTask;
        int places = -1;
        var change = new BlogChange("I like it.", "I like it, I like it.", "", "");
        Assert.Contains("3 times", window.Accept(change, n => places = n));
        Press(window.PassageBarButtons, "One by one");
        Assert.StartsWith("1 of 3.", window.PassageBarText.Text);
        Press(window.PassageBarButtons, "No, skip it");
        Assert.StartsWith("2 of 3.", window.PassageBarText.Text);
        Assert.Equal(Twice.IndexOf("I like it.", 20, StringComparison.Ordinal), window.DraftBox.SelectionStart);
        // Typing in between moves the places that are left.
        window.DraftBox.Select(0, 0);
        window.DraftBox.SelectedText = "Hello.\n";
        Press(window.PassageBarButtons, "Yes, change it");
        Assert.StartsWith("3 of 3.", window.PassageBarText.Text);
        Assert.Equal(-1, places);
        Press(window.PassageBarButtons, "Stop");
        Assert.Equal(1, places);
        Assert.Equal("Hello.\n# Lamp\n\nI like it.\n\nThe lamp is on.\n\nI like it, I like it.\n\nAnd again: I like it. Done.", window.DraftBox.Text);

        // The one place is known now, so another version goes there without a question.
        Assert.Null(window.UseVersion(change, "Fine."));
        Assert.Equal("Hello.\n# Lamp\n\nI like it.\n\nThe lamp is on.\n\nFine.\n\nAnd again: I like it. Done.", window.DraftBox.Text);
    }, Twice);

    [Fact]
    public void AVersionForSeveralPlaces_AndEscape_AndShowInText() => Run(async window =>
    {
        _answers.Enqueue("<change><why>w</why><old>I like it.</old><new></new></change>");
        await Ask(window, "Shorter?");
        _answers.Enqueue("<version>One.</version><version>Two.</version>");
        Press(window.TranscriptPanel, "5 other versions");
        await BlogRewriteTests.Idle(window);
        Press(window.TranscriptPanel, "Use this");
        Press(window.PassageBarButtons, "Cancel");
        Assert.Contains(Texts(window.TranscriptPanel), t => t.StartsWith("Nothing changed."));
        Assert.Equal(Twice, window.DraftBox.Text);

        Press(window.TranscriptPanel, "Use this");
        Press(window.PassageBarButtons, "Change all 3");
        Assert.Equal(Twice.Replace("I like it.", "One."), window.DraftBox.Text);

        Press(window.TranscriptPanel, "Show in text");
        Assert.Contains("number 1", window.PassageBarText.Text);
        int first = window.DraftBox.SelectionStart;
        Press(window.PassageBarButtons, "Next");
        Assert.True(window.DraftBox.SelectionStart > first);
        Assert.Equal("One.", window.DraftBox.SelectedText);
        Press(window.PassageBarButtons, "Previous");
        Press(window.PassageBarButtons, "Previous");
        Assert.Contains("number 3", window.PassageBarText.Text);
        Press(window.PassageBarButtons, "Close");

        // A passage that was removed can still get another version, in the same place.
        var removed = new BlogChange("The lamp is on.", "", "", "");
        Assert.Null(window.Accept(removed));
        Assert.Null(window.UseVersion(removed, "Dark."));
        Assert.Contains("One.\n\nDark.\n\nOne.", window.DraftBox.Text);
    }, Twice);

    [Fact]
    public void AProposalAboutTheSelectedPassage_ChangesThatPlace() => Run(async window =>
    {
        window.DraftBox.Select(Twice.LastIndexOf("I like it.", StringComparison.Ordinal), 10);
        _answers.Enqueue("<change><why>w</why><old>I like it.</old><new>Love.</new></change>");
        await Ask(window, "Shorter?");
        window.DraftBox.Select(0, 0);
        window.DraftBox.SelectedText = "Hello.\n";
        Press(window.TranscriptPanel, "Accept");
        Assert.EndsWith("And again: Love. Done.", window.DraftBox.Text);
        Assert.Equal(2, window.DraftBox.Text.Split("I like it.").Length - 1);
    }, Twice);

    // ---- Gone ----

    [Fact]
    public void APassageThatIsGone_OffersTheClosestOne_OrAPlaceOfYourOwn_OrANewProposal() => Run(async window =>
    {
        int places = -1;
        window.DraftBox.Text = Twice.Replace("The lamp is on.", "My old lamp is on.");
        Assert.NotNull(window.Accept(new BlogChange("The lamp is on.", "It burns.", "", ""), n => places = n));
        Assert.Equal("My old lamp is on.", window.DraftBox.SelectedText);
        Press(window.PassageBarButtons, "Replace the selection");
        Assert.Equal(1, places);
        Assert.Contains("\n\nIt burns.\n\n", window.DraftBox.Text);

        string before = window.DraftBox.Text;
        Assert.NotNull(window.Accept(new BlogChange("Completely different words here.", "New.", "short", "")));
        Assert.Contains("nothing looks like it", window.PassageBarText.Text);
        Press(window.PassageBarButtons, "Replace the selection");
        Assert.Equal(before, window.DraftBox.Text);
        window.DraftBox.Select(before.Length, 0);
        Press(window.PassageBarButtons, "Put it at the cursor");
        Assert.Equal(before + "New.", window.DraftBox.Text);

        _answers.Enqueue("Not needed any more.");
        window.UserInput.Text = "I was typing this.";
        window.Accept(new BlogChange("Completely different words here.", "Else.", "", ""));
        Press(window.PassageBarButtons, "Ask for a new proposal");
        await BlogRewriteTests.Idle(window);
        Assert.Contains("Completely different words here.", Assert.Single(_prompts));
        Assert.Equal("I was typing this.", window.UserInput.Text);
    }, Twice);

    [Theory]
    [InlineData("One. My small lamp burns at night, always. Two.", "The small lamp burns at night.", "My small lamp burns at night, always.")]
    [InlineData("- The lamp uses 7 watts.\n- Else.", "The lamp uses 5 watts.", "The lamp uses 7 watts.")]
    [InlineData("The lamp uses [7 watts](https://a.example/b.c). Else.", "The lamp uses 5 watts.", "The lamp uses [7 watts](https://a.example/b.c).")]
    [InlineData("Nothing alike.", "The lamp uses 5 watts.", null)]
    [InlineData("", "The lamp.", null)]
    public void Closest_FindsTheEditedSentence(string text, string passage, string? expected)
    {
        bool found = PassageFinder.Closest(text, passage, out int start, out int length);
        Assert.Equal(expected, found ? text.Substring(start, length) : null);
    }

    [Fact]
    public void All_PrefersWholeWords()
    {
        Assert.Equal([0, 12], PassageFinder.All("kat, katten kat", "kat").Select(p => p.Start));
        Assert.Single(PassageFinder.All("katten", "kat"));
        Assert.Empty(PassageFinder.All("", "kat"));
    }

    // ---- A complete new version ----

    [Fact]
    public void NewVersion_GetsEverythingThatWasSaid_AndReplacesTheTextOnlyAfterUse() => Run(async window =>
    {
        window.AddSourceForTests(new SessionSource("Lamp data", SessionSourceKind.Text, "This lamp uses 7 watts."));
        _answers.Enqueue(
            Finding("The lamp uses 5 watts.", "It is 7.", "The lamp uses 7 watts.") +
            Finding("I bought it once.", "No proof of buying.", null));
        await window.RunChecksAsync(BlogCheckKind.Facts);
        // The third remark is Folio's own: no source holds the address in the draft.
        List<Button> dismiss = Buttons(window.ChecksPanel).Where(b => b.Content as string == "Dismiss").ToList();
        Assert.Equal(3, dismiss.Count);
        dismiss[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        _answers.Enqueue("<change><why>w</why><old># Lamp</old><new># Rejected title</new></change>");
        await Ask(window, "A title?");
        Press(window.TranscriptPanel, "Reject");
        window.DraftBox.Select(window.DraftBox.Text.IndexOf("\n\n## Vragen", StringComparison.Ordinal), 0);
        window.DraftBox.SelectedText = " My own edit.";
        string mine = window.DraftBox.Text;

        window.NewVersionButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(window.NewVersionTab.IsSelected);
        List<string> plan = Texts(window.NewVersionPanel);
        Assert.Contains("•  Facts: 2 open remarks, but the text changed after it", plan);
        Assert.Contains("•  Style: not run yet", plan);
        Assert.Contains("•  Your decisions about changes: 0 accepted, 1 rejected", plan);
        Assert.Contains("Waar kocht je de lamp?", plan);
        Assert.Contains(Buttons(window.NewVersionPanel), b => b.Content as string == "Run the four checks first");
        Boxes(window.NewVersionPanel).Single(b => !b.IsReadOnly).Text = "Bij een kringloopwinkel in Utrecht.";

        const string article = "# Lamp\n\nThe lamp uses 7 watts. My own edit.\n\nI bought it in Utrecht in 1987, for \u201Cthe price of two very good sandwiches\u201D. See https://invented.example/x.\n\n## Vragen aan Julius\n\n- Was hij duur?";
        _answers.Enqueue($"<article>\n{article}\n</article>\n<report>Watts corrected.</report>");
        await window.WriteNewVersionAsync();

        string prompt = _prompts[^1];
        Assert.Contains("My own edit.", prompt);
        Assert.Contains("It is 7.", prompt);
        Assert.Contains("this check read an older version", prompt);
        Assert.Contains("Suggestion: The lamp uses 7 watts.", prompt);
        Assert.True(prompt.IndexOf("No proof of buying.", StringComparison.Ordinal) > prompt.IndexOf("## Points that the author set aside", StringComparison.Ordinal));
        Assert.True(prompt.IndexOf("# Rejected title", StringComparison.Ordinal) > prompt.IndexOf("## Changes that the author rejected", StringComparison.Ordinal));
        Assert.Contains("A title?", prompt);
        Assert.Contains("kringloopwinkel in Utrecht", prompt);
        Assert.Contains("This lamp uses 7 watts.", prompt);
        Assert.Contains("MORAL", prompt);

        Assert.Equal(mine, window.DraftBox.Text);
        BlogVersion version = window.VersionForTests!;
        Assert.Equal(["Was hij duur?"], version.Questions);
        Assert.Equal("Watts corrected.", version.Report);
        Assert.DoesNotContain("invented.example", version.Article);
        Assert.Contains(version.Warnings, w => w.Contains("1987") && !w.Contains("7;"));
        Assert.Contains(version.Warnings, w => w.Contains("two very good sandwiches"));
        Assert.Contains(version.Warnings, w => w.Contains("https://example.org/lamp"));
        Assert.Contains(version.Warnings, w => w.Contains("invented.example"));

        Assert.Contains("not the current article", window.SessionForTests!.BuildNotesMarkdown());
        Press(window.NewVersionPanel, "Use this version");
        Assert.Equal(version.Article, window.DraftBox.Text);
        Assert.DoesNotContain("not the current article", window.SessionForTests.BuildNotesMarkdown());
        Assert.True(window.DraftBox.Undo());
        Assert.Equal(mine, window.DraftBox.Text);
        Assert.True(window.DraftBox.Redo());
        Press(window.NewVersionPanel, "Put my earlier text back");
        Assert.Equal(mine, window.DraftBox.Text);
        Press(window.NewVersionPanel, "Keep my text");
        Assert.DoesNotContain(Buttons(window.NewVersionPanel), b => b.Content as string == "Use this version");
        Press(window.NewVersionPanel, "Show the last new version");
        Assert.Contains(Buttons(window.NewVersionPanel), b => b.Content as string == "Use this version");
    }, Draft);

    [Fact]
    public void EditsAfterANewVersion_AreNamed_AndChecksCanRunFirst() => Run(async window =>
    {
        window.NewVersionButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        _answers.Enqueue("<no_findings/>");
        _answers.Enqueue("<no_findings/>");
        Press(window.NewVersionPanel, "Run the four checks first");
        await BlogRewriteTests.Idle(window);
        Assert.Equal(4, window.SessionForTests!.Reports.Count);
        Assert.DoesNotContain(Buttons(window.NewVersionPanel), b => b.Visibility == Visibility.Visible && ((string)b.Content).StartsWith("Run "));

        _answers.Enqueue($"<article>{Draft.Replace("5 watts", "few watts")}</article>");
        await window.WriteNewVersionAsync();
        TextBlock age = Blocks(window.NewVersionPanel).Single(t => t.Text.StartsWith("You changed the article after"));
        Assert.Equal(Visibility.Collapsed, age.Visibility);
        window.DraftBox.Select(0, 0);
        window.DraftBox.SelectedText = "Late. ";
        Assert.Equal(Visibility.Visible, age.Visibility);
    }, Draft);

    [Theory]
    [InlineData("<article># Lamp\n\nThe lamp uses", "stops before the end")]
    [InlineData("I cannot do that.", "no complete article")]
    public void AnIncompleteAnswer_IsNotShownAsAnArticle(string reply, string expected)
    {
        var session = new BlogPostService(AppSettings.Load(), "Lamp", Draft, factory: (_, _) => new Fake(this));
        session.StartFromDocument();
        _answers.Enqueue(reply);
        var problem = Assert.ThrowsAsync<InvalidOperationException>(() => session.WriteNewVersionAsync()).GetAwaiter().GetResult();
        Assert.Contains(expected, problem.Message);
        Assert.Contains("Your text did not change", problem.Message);
        Assert.Equal(Draft, session.Draft);
    }

    [Fact]
    public void Decisions_CountOnlyWhileTheyAreInTheText()
    {
        var session = new BlogPostService(AppSettings.Load(), "Lamp", Draft, factory: (_, _) => new Fake(this));
        session.StartFromDocument();
        BlogChange change = session.Propose("The lamp uses 5 watts.", "Seven watts it is.", "", "");
        change.State = BlogChangeState.Accepted;
        Assert.DoesNotContain("## Changes that the author accepted", session.BuildNewVersionUserPrompt());
        session.SetDraft(Draft.Replace("The lamp uses 5 watts.", "Seven watts it is."));
        Assert.Contains("## Changes that the author accepted", session.BuildNewVersionUserPrompt());
    }

    [Fact]
    public void Questions_AreReadInBothLanguages()
    {
        Assert.Equal(["Waar kocht je de lamp?", "Was hij duur?"], BlogReplyParser.Questions(Draft));
        Assert.Equal(["Why?"], BlogReplyParser.Questions("Text? Yes.\n\n**Questions for Julius**\n\n1. Why?\n\n## Sources\n\nWho?"));
        Assert.Empty(BlogReplyParser.Questions("# Lamp\n\nWhy?"));
    }

    [Fact]
    public void Diff_KeepsBothTexts_AndMarksOnlyWhatDiffers()
    {
        const string before = "# Lamp\n\nThe lamp uses 5 watts at night.\n\nGone for good now.\n\nSame.";
        const string after = "# Lamp\n\nThe lamp uses 7 watts at night.\n\nSame.\n\nBrand new ending here.";
        IReadOnlyList<DiffLine> lines = ArticleDiff.Compare(before, after);
        string Side(DiffKind other) => string.Join("\n\n", lines
            .Select(l => string.Concat(l.Runs.Where(r => r.Kind != other).Select(r => r.Text))).Where(t => t.Length > 0));
        Assert.Equal(before, Side(DiffKind.Added));
        Assert.Equal(after, Side(DiffKind.Removed));
        Assert.Equal((2, 1, 1), (lines.Count(l => l.IsSame), lines.Count(l => l.IsNew), lines.Count(l => l.IsGone)));
        Assert.Equal(["5", "7"], lines.Single(l => l.Runs.Count > 1).Runs.Where(r => r.Kind != DiffKind.Same).Select(r => r.Text));
        Assert.Empty(ArticleDiff.Compare("", ""));
    }

    [Fact]
    public void AfterAWholeReplacement_AndChangeAll_TheArticleIsDrawnAsItsTextIs()
    {
        string filler = string.Join("\n\n", Enumerable.Range(0, 25).Select(i => $"Paragraph {i} has some words that wrap over the line when the window is narrow enough. I like it. And more words follow here."));
        Run(async window =>
        {
            window.DraftBox.ScrollToVerticalOffset(400);
            BlogRewriteTests.Settle();
            window.Accept(new BlogChange("I like it.", "I like it a lot, and I say so at some length, so that the line wraps in another place.", "", ""));
            Press(window.PassageBarButtons, "Change all 25");
            AssertDrawnRight(window.DraftBox);
            _answers.Enqueue("<article>" + filler.Replace("some words", "a few other words, more than before, and") + "</article>");
            await window.WriteNewVersionAsync();
            Press(window.NewVersionPanel, "Use this version");
            AssertDrawnRight(window.DraftBox);
            window.DraftBox.Undo();
            AssertDrawnRight(window.DraftBox);
        }, filler);
    }

    private static void AssertDrawnRight(TextBox box)
    {
        BlogRewriteTests.Settle();
        double offset = box.VerticalOffset;
        byte[] drawn = BlogRewriteTests.Pixels(box);
        box.FontSize += 1;
        BlogRewriteTests.Settle();
        box.FontSize -= 1;
        BlogRewriteTests.Settle();
        box.ScrollToVerticalOffset(offset);
        BlogRewriteTests.Settle();
        Assert.True(drawn.Zip(BlogRewriteTests.Pixels(box)).Count(p => Math.Abs(p.First - p.Second) > 40) < 400, "The article is drawn wrongly.");
    }

    private static string Finding(string passage, string problem, string? suggestion) =>
        $"<finding><passage>{passage}</passage><problem>{problem}</problem><basis>S1</basis><basis_quote>uses 7 watts</basis_quote>" +
        (suggestion is null ? "" : $"<suggestion>{suggestion}</suggestion>") + "</finding>";

    private static void Run(Func<BlogWindow, Task> test, string text) => BlogRewriteTests.Run(test, text);

    private static async Task Ask(BlogWindow window, string question)
    {
        window.UserInput.Text = question;
        await window.AskAsync(askA: true, askB: false);
    }

    private static void Press(DependencyObject parent, string content) =>
        Buttons(parent).First(b => b.Content as string == content).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static List<Button> Buttons(DependencyObject parent) => BlogRewriteTests.Find(parent).ToList();

    private static IEnumerable<DependencyObject> Tree(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().Where(c => c is not TextElement and not FlowDocument)
            .SelectMany(c => Tree(c).Prepend(c));

    private static IEnumerable<TextBlock> Blocks(DependencyObject parent) => Tree(parent).OfType<TextBlock>();

    private static IEnumerable<TextBox> Boxes(DependencyObject parent) => Tree(parent).OfType<TextBox>();

    private static List<string> Texts(DependencyObject parent) =>
        [.. Blocks(parent).Select(t => t.Text), .. Boxes(parent).Select(t => t.Text)];

    private sealed class Fake(BlogNewVersionTests owner) : IAiClient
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
