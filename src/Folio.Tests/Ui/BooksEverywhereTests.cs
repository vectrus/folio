using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Ui;

/// <summary>Books as a choice in every search, and the OpenAlex key. Every source, page, and model is a fake.</summary>
public sealed class BooksEverywhereTests : IDisposable
{
    private readonly string _root = WpfTestHost.TempFolder("Folio-books-");
    private readonly FakeSource _good = new("Good Books", [new BookHit("1", "Discourses", "Epictetus", "en", "https://books.test/1")]);
    private readonly FakeSource _empty = new("Empty Shelf", []);
    private readonly FakeSource _broken = new("Broken Shop", null);

    public BooksEverywhereTests()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.SetApiKey(AiProvider.Anthropic, "test-key");
        settings.Save();
        BookWebSearch.SourcesForTests = [_empty, _good, _broken];
    }

    public void Dispose()
    {
        BookWebSearch.SourcesForTests = null;
        BlogWindow.ClientFactoryForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task ARound_GetsThePassages_AndNamesEveryPlace()
    {
        var statuses = new List<string>();
        PackedPromptContext packed = await Round(WebSearchProviderKind.Books, statuses);

        Assert.Contains("a thief stole my iron lamp", packed.WebSearchMarkdown);
        Assert.Contains("Discourses, Epictetus", packed.WebSearchMarkdown);
        Assert.Contains("translated by George Long, second edition, Good Books", packed.WebSearchMarkdown);
        Assert.Contains("https://books.test/1", packed.WebSearchMarkdown);
        Assert.True(packed.WebSearchMarkdown.Length < 8_000);
        WebSearchHit hit = Assert.Single(packed.WebHits!);
        Assert.StartsWith("# Discourses, Epictetus", hit.BookText);
        Assert.Contains("a thief stole my iron lamp", hit.BookText);
        Assert.Equal("Books: nothing in Empty Shelf; 1 from Good Books; Broken Shop did not work (offline). You can search again later for the rest.", packed.BookNote);
        Assert.Contains(packed.BookNote, packed.StatusSummary);
        Assert.Contains("Looking in Good Books. The first time, Folio downloads 6 MB…", statuses);
        // The document goes to no place with books, only the search words.
        Assert.Equal(["iron lamp"], _good.Asked!.Queries);
        Assert.Empty(_good.Asked.Wishes);
    }

    [Fact]
    public async Task NothingFound_LeavesANextStep_AndASingleWordCountsAsATitle()
    {
        BookWebSearch.SourcesForTests = [_empty, _broken];
        WebSearchResult result = await BookWebSearch.SearchAsync(["Discourses"], 10_000, null, default);
        Assert.Empty(result.Hits);
        Assert.Contains("Try other words", result.StatusSummary);
        Assert.Contains("another provider", result.StatusSummary);
        Assert.Equal("Discourses", Assert.Single(_empty.Asked!.Wishes).Title);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BookWebSearch.SearchAsync(["Discourses"], 10_000, null, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ManyBooks_ShareTheRoom_AndEachPlaceComesFirstInTurn()
    {
        BookHit[] Shelf(string place) => [.. Enumerable.Range(1, 3).Select(i => new BookHit($"{i}", $"Book {place}{i}", "", "en", $"https://books.test/{place}{i}"))];
        BookWebSearch.SourcesForTests = [new FakeSource("A", Shelf("a")), new FakeSource("B", Shelf("b"))];
        WebSearchResult result = await BookWebSearch.SearchAsync(["iron lamp"], 6_000, null, default);
        Assert.Equal(["A", "B", "A", "B", "A", "B"], result.Hits.Select(h => h.Provider));
        Assert.InRange(result.Markdown.Length, 1, 8_000);
        Assert.Equal(6, result.Markdown.Split("a thief stole my iron lamp").Length - 1);
    }

    [Fact]
    public async Task TheWebSearchItself_GivesNoBooks_SoTheHelpInBlogPostReadsThemOnce()
    {
        WebSearchResult result = await new WebSearchService(AppSettings.Load()).SearchAsync(WebSearchProviderKind.Books, ["iron lamp"]);
        Assert.Empty(result.Hits);
        Assert.Empty(result.Warnings);
        Assert.Null(_good.Asked);
    }

    [Fact]
    public void EveryWindow_OffersBooks_AndStartsWithBoth() => WpfTestHost.RunSta(() =>
    {
        void Check(Window window, ComboBox combo)
        {
            Assert.Contains(WebSearchProviderKind.Books, combo.Items.Cast<object>());
            Assert.Equal(WebSearchProviderKind.Both, combo.SelectedItem);
            Assert.Contains("not books", (string)combo.ToolTip);
            window.Close();
        }

        var research = new ResearchWindow("Notes", "# Notes", _ => { });
        research.WebProviderCombo.SelectedItem = WebSearchProviderKind.Books;
        Assert.Contains("Web: Books", research.ContextStatusText.Text);
        research.WebProviderCombo.SelectedItem = WebSearchProviderKind.Both;
        Check(research, research.WebProviderCombo);
        var ideas = new ResearchWindow("Notes", "# Notes", _ => { }, ResearchMode.GapMap);
        Check(ideas, ideas.WebProviderCombo);
        var redTeam = new RedTeamWindow("Notes", "# Notes", _ => { });
        Check(redTeam, redTeam.WebProviderCombo);
        var discuss = new DiscussWindow(
            () => new DiscussHostState(new DiscussTabSnapshot("tab1", "Notes", "# Notes", ""), [new DiscussTabSnapshot("tab1", "Notes", "# Notes", "")]),
            _ => { },
            (_, _) => { },
            _ => { });
        Check(discuss, discuss.WebProviderCombo);
        var blog = new BlogWindow("Notes", "# Notes", _ => { });
        Check(blog, blog.WebProviderCombo);
        var edit = new SelectionAssistWindow("Notes", "A short text.", 0, 7, SelectionAssistAction.Edit);
        Check(edit, edit.WebProviderCombo);
        var links = new LinkSearchDialog("lamp", saveToMemory: false);
        Check(links, links.ProviderCombo);
    });

    [Fact]
    public void AChosenBook_BecomesASourceWithItsPassages() => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        await Task.CompletedTask;
        var dialog = Dialog("iron lamp");
        dialog.Loaded += async (_, _) =>
        {
            Click(dialog.SearchButton);
            await Until(() => dialog.HitList.Items.Count > 0);
            Assert.Contains("Broken Shop did not work (offline)", dialog.StatusText.Text);
            Assert.Equal("Search", dialog.SearchButton.Content);
            dialog.HitList.SelectAll();
            Click(BlogRewriteTests.Find(dialog).First(b => b.Content as string == "Add as sources"));
        };
        Assert.True(dialog.ShowDialog());

        SessionSource source = Assert.Single(dialog.AddedSources);
        Assert.Equal("https://books.test/1", source.Url);
        Assert.StartsWith("# Discourses, Epictetus\n\ntranslated by George Long", source.Markdown);
        Assert.Contains("a thief stole my iron lamp", source.Markdown);
        LibraryItem saved = Assert.Single(LibraryStore.FromSettings().ListProjects().SelectMany(p => p.Items), i => i.Title == source.Title);
        Assert.Equal(LibraryItemKind.Source, saved.Kind);
    });

    [Fact]
    public void ALongBookSearch_CanBeStopped() => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        _good.Wait = true;
        var dialog = Dialog("iron lamp");
        dialog.Show();
        Click(dialog.SearchButton);
        await Until(() => dialog.StatusText.Text.Contains("downloads 6 MB"));
        Assert.Equal("Stop", dialog.SearchButton.Content);
        Click(dialog.SearchButton);
        await Until(() => dialog.StatusText.Text.StartsWith("Stopped."));
        Assert.Equal("Search", dialog.SearchButton.Content);
        dialog.Close();
    });

    [Fact]
    public void TheFirstDraft_ReadsTheBooks_AndSaysWhatEachPlaceGave() => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        var prompts = new List<string>();
        BlogWindow.ClientFactoryForTests = (_, _) => new Fake(prompts);
        var window = new BlogWindow("Lamp", "# Lamp\n\nNotes.", _ => { }) { Left = -6000, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.WebProviderCombo.SelectedItem = WebSearchProviderKind.Books;
        window.SearchQueriesBox.Text = "iron lamp";
        Click(window.StartButton);
        await Until(() => window.StatusText.Text.StartsWith("The draft is in the editor"));
        Assert.Contains("a thief stole my iron lamp", Assert.Single(prompts));
        Assert.Contains("1 from Good Books; Broken Shop did not work (offline)", window.StatusText.Text);
        window.SetBusyForTests(false);
        BlogWindow.CloseAnswerForTests = MessageBoxResult.No;
        window.Close();
        BlogWindow.CloseAnswerForTests = null;
    });

    [Fact]
    public async Task OpenAlex_SendsTheKeyOnlyWhenThereIsOne_AndNeverShowsIt()
    {
        var web = new FakeWeb();
        using var http = new HttpClient(web);
        await new OpenAlexSearchClient(httpClient: http).SearchAsync("lamp", 3);
        Assert.DoesNotContain("api_key", web.Asked);
        await new OpenAlexSearchClient("se cret", http).SearchAsync("lamp", 3);
        Assert.EndsWith("&api_key=se%20cret", web.Asked);

        web.Status = HttpStatusCode.Forbidden;
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => new OpenAlexSearchClient("secret", http).SearchAsync("lamp", 3));
        Assert.Contains("remove it to search without a key", refused.Message);
        Assert.DoesNotContain("secret", refused.ToString());
    }

    [Fact]
    public void TheOpenAlexKey_IsSavedProtected_KeptAndRemoved() => WpfTestHost.RunSta(() =>
    {
        void Change(Action<SettingsWindow> change)
        {
            var window = new SettingsWindow();
            change(window);
            window.PersistFromUi();
            window.Close();
        }

        Change(w => w.OpenAlexKeyBox.Password = "open-secret");
        Assert.DoesNotContain("open-secret", File.ReadAllText(AppSettings.SettingsPath));
        Assert.Equal("open-secret", SecretStore.Unprotect(AppSettings.Load().OpenAlexApiKeyProtected));
        Change(w => Assert.DoesNotContain("open-secret", w.OpenAlexKeyStatus.Text));
        Assert.Equal("open-secret", SecretStore.Unprotect(AppSettings.Load().OpenAlexApiKeyProtected));

        string? before = Environment.GetEnvironmentVariable("OPENALEX_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENALEX_API_KEY", " from-env ");
            Assert.Equal("from-env", AppSettings.Load().GetOpenAlexApiKey());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENALEX_API_KEY", before);
        }

        Change(w => Click(BlogRewriteTests.Find(w.OpenAlexKeyBox.Parent).First(b => b.Content as string == "Remove")));
        Assert.Empty(SecretStore.Unprotect(AppSettings.Load().OpenAlexApiKeyProtected));
    });

    private static Task<PackedPromptContext> Round(WebSearchProviderKind kind, List<string> statuses) => RoundContextBuilder.BuildAsync(
        AppSettings.Load(), "Lamp", "A private document.", false, null, null, false, false, true, "iron lamp", kind, default, onStatus: statuses.Add);

    private static LinkSearchDialog Dialog(string words)
    {
        var dialog = new LinkSearchDialog(words, saveToMemory: true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000 };
        dialog.ProviderCombo.SelectedItem = WebSearchProviderKind.Books;
        return dialog;
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static async Task Until(Func<bool> ready)
    {
        for (int i = 0; i < 400 && !ready(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(ready());
    }

    /// <param name="books">Null for a place that does not answer.</param>
    internal sealed class FakeSource(string name, IReadOnlyList<BookHit>? books) : IBookSource
    {
        public string Name => name;

        public string RightsNote => "Free of copyright in the USA.";

        public string SearchStatus => $"Looking in {name}. The first time, Folio downloads 6 MB…";

        public BookSearch? Asked { get; private set; }

        public bool Wait { get; set; }

        public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
        {
            Asked = search;
            cancellation.ThrowIfCancellationRequested();
            await Task.Delay(Wait ? Timeout.Infinite : 1, cancellation);
            return books ?? throw new HttpRequestException("offline.");
        }

        public Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation) => Task.FromResult<BookText?>(new BookText(
            book, book.Authors, "George Long", "second edition", new string('p', 5_000) + "\n\nYesterday a thief stole my iron lamp, he said.\n\n" + new string('q', 5_000)));
    }

    private sealed class FakeWeb : HttpMessageHandler
    {
        public string Asked { get; private set; } = string.Empty;

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent("{\"results\":[]}") });
        }
    }

    private sealed class Fake(List<string> prompts) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            prompts.Add(userPrompt);
            return Task.FromResult("# Lamp\n\nA draft.");
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
