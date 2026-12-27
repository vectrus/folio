using System.Windows;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ui;

/// <summary>Library documents that the research or a question names reach the writer. Every model is a fake.</summary>
public sealed class BlogLibraryTests : IDisposable
{
    private const string Research = "# Plan\n\nThink of *Against the Machine Age* and of Seneca Letter 18.";
    private readonly string _root = WpfTestHost.TempFolder("Folio-bloglibrary-");
    private readonly List<string> _prompts = [];
    private readonly LibraryStore _store;
    private readonly LibraryProject _reading;

    public BlogLibraryTests()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.Save();
        BlogWindow.ClientFactoryForTests = (_, _) => new Fake(_prompts);
        BlogWindow.CloseAnswerForTests = MessageBoxResult.No;
        _store = LibraryStore.FromSettings();
        _reading = _store.CreateProject("Reading");
        _store.AddMarkdownItem(_reading.Id, "Seneca Letter 18: On Festivals (imported)", "Set aside a number of days. ZETA", LibraryItemKind.Source);
        _store.AddMarkdownItem(_reading.Id, "Against the Machine Age - Some Publisher", "Experts decide too much. OMEGA", LibraryItemKind.Source);
    }

    public void Dispose()
    {
        BlogWindow.ClientFactoryForTests = null;
        BlogWindow.CloseAnswerForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    private static List<string> Titles(BlogWindow window) =>
        window.SourceList.Items.Cast<SessionSource>().Select(s => s.Title).Order().ToList();

    private static BlogWindow Open(string text)
    {
        var window = new BlogWindow("Plan", text, _ => { });
        window.Prefill(ArticleInput.FromDocument("Plan", text));
        return window;
    }

    [Fact]
    public void DocumentsThatTheResearchNames_AreAttachedBeforeStart_AndStayAwayAfterRemoval() => Run(async () =>
    {
        BlogWindow window = Open(Research);
        Assert.Equal(["Against the Machine Age - Some Publisher", "Seneca Letter 18: On Festivals (imported)"], Titles(window));
        Assert.Contains("Seneca Letter 18", window.SourcesNote.Text);

        window.SourceList.SelectedItem = window.SourceList.Items.Cast<SessionSource>().Single(s => s.Title.StartsWith("Seneca"));
        window.RemoveSourceButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        window.Show();
        await window.EditDocumentAsync();
        window.UserInput.Text = "What does Seneca Letter 18 say?";
        await window.AskAsync(askA: true, askB: false);
        Assert.Equal(["Against the Machine Age - Some Publisher"], Titles(window));
        Assert.Contains("OMEGA", Assert.Single(_prompts));
        window.Close();
    });

    [Fact]
    public void ADocumentThatOnlyTheQuestionNames_ReachesTheAnswer() => Run(async () =>
    {
        BlogWindow window = Open("# Plan\n\nA day without tools.");
        Assert.Empty(Titles(window));
        window.Show();
        await window.EditDocumentAsync();
        window.UserInput.Text = "Use Against the Machine Age, it is in the library.";
        await window.AskAsync(askA: true, askB: false);
        Assert.Contains("OMEGA", Assert.Single(_prompts));
        Assert.Contains("Against the Machine Age", window.StatusText.Text);
        window.Close();
    });

    [Fact]
    public void WithoutLibraryAndMemory_NothingIsAttached() => Run(async () =>
    {
        var window = new BlogWindow("Plan", Research, _ => { });
        window.MemoryCheck.IsChecked = false;
        window.Prefill(ArticleInput.FromDocument("Plan", Research));
        window.Show();
        await window.EditDocumentAsync();
        window.UserInput.Text = "What does Seneca Letter 18 say?";
        await window.AskAsync(askA: true, askB: false);
        Assert.Empty(Titles(window));
        Assert.DoesNotContain("ZETA", Assert.Single(_prompts));
        window.Close();
    });

    [Fact]
    public void PrivateProjects_TheDocumentItself_AndOldBlogSessions_StayOut()
    {
        _store.AddMarkdownItem(_reading.Id, "Plan", Research, LibraryItemKind.Source);
        _store.AddMarkdownItem(_reading.Id, "Blog draft", "# Blog draft: Plan\n\nOld text.", LibraryItemKind.Source);
        LibraryProject secret = _store.CreateProject("Secret");
        _store.AddMarkdownItem(secret.Id, "Private diary of a year", "Hidden.", LibraryItemKind.Source);
        _store.SetProjectSharing(secret.Id, ProjectSharing.ThisProjectOnly);
        string corpus = Research + " My blog draft. Private diary of a year.";
        Assert.Equal(2, LibraryMentionFinder.FindForArticle(_store, corpus, [], "Plan", Research).Count);
    }

    [Fact]
    public void ALongSource_DoesNotPushTheLastOneOutOfAQuestion() => Run(async () =>
    {
        BlogWindow window = new("Plan", Research, _ => { });
        window.Prefill(ArticleInput.FromDocument("Plan", Research) with
        {
            Sources = [new SessionSource("Long book", SessionSourceKind.Text, string.Join(' ', Enumerable.Repeat("word", 30_000)))],
        });
        window.Show();
        await window.EditDocumentAsync();
        window.UserInput.Text = "Shorter?";
        await window.AskAsync(askA: true, askB: false);
        Assert.Contains("ZETA", Assert.Single(_prompts));
        Assert.Contains("OMEGA", _prompts[0]);
        window.Close();
    });

    [Fact]
    public void MemoryForAnArticle_SkipsWhatIsKnown_AndGivesLongerPassages()
    {
        string text = string.Join(' ', Enumerable.Range(0, 60).Select(i => $"Canal lock keepers raise barges with sluice gates, note {i}."));
        LibraryItem known = _store.AddMarkdownItem(_reading.Id, "Canal plan", text, LibraryItemKind.Source);
        _store.AddMarkdownItem(_reading.Id, "Canal history", text.Replace("note", "year"), LibraryItemKind.Source);
        string memory = SessionWindowSupport.RefreshMemoryMarkdown(
            AppSettings.Load(), "canal lock keepers sluice gates barges", null, true, MemoryReach.ForArticle([known.Id]));
        Assert.Contains("Canal history", memory);
        Assert.DoesNotContain("Canal plan", memory);
        Assert.True(memory.Length > 900, memory.Length.ToString());
    }

    private static void Run(Func<Task> test) => BlogArticleFlowTests.RunWithDispatcher(test);

    private sealed class Fake(List<string> prompts) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            prompts.Add(userPrompt);
            return Task.FromResult("Fine.");
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }
}
