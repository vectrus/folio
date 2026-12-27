using Folio.App;
using Folio.App.Ai;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Library;

/// <summary>Invented posts. They must reach every session, and never pass for proof from somebody else.</summary>
public sealed class PublishedPostTests : IDisposable
{
    private const string Address = "https://lamps.example/canal-lamps/";
    private const string Subject = "Canal lamps burn whale oil beside the lock keeper stairs.";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Folio-posts-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;
    private readonly ArticleStore _articles;

    public PublishedPostTests()
    {
        _store = new LibraryStore(_root);
        _store.EnsureInitialized();
        _articles = new ArticleStore(_store);
    }

    public void Dispose()
    {
        GeometricMemoryStore.ResetSnapshotsForTests(_root);
        Directory.Delete(_root, recursive: true);
    }

    private static WebsitePost Post(string title = "Canal lamps", string url = Address, string text = Subject, string language = "en", string? of = null) =>
        new(title, url, new DateTimeOffset(2026, 3, 4, 8, 0, 0, TimeSpan.Zero), language, of, $"# {title}\n\n{text} I would light them again.");

    private GeometricMemoryQueryResult Query(string text = Subject) =>
        GeometricMemoryStore.ForLibrary(_store).Query(_store, text, 40_000, excludeProjectIds: _store.ListPrivateProjectIds(), mentionText: text);

    [Fact]
    public void APostIsAddedOnce_WithItsAddress_AndIsNeverOverwritten()
    {
        LibraryItemRef added = _articles.AddPost(Post())!;
        LibraryItem item = _store.GetProject(added.ProjectId)!.Items.Single();
        Assert.Equal(ArticleStore.PublishedProjectName, _store.GetProject(added.ProjectId)!.Name);
        Assert.Equal(LibraryItemKind.Blog, item.Kind);
        Assert.Equal((Address, "lamps.example", "en"), (item.Publication!.Url, item.Publication.Place, item.Publication.Language));

        Assert.Equal(PostState.InLibrary, _articles.StateOf(Post()));
        WebsitePost edited = Post(text: "Another text.");
        Assert.Equal(PostState.Changed, _articles.StateOf(edited));
        Assert.Null(_articles.AddPost(edited));
        Assert.Contains("whale oil", _store.ReadItemMarkdown(added.ProjectId, added.ItemId));
        Assert.Equal(PostState.New, _articles.StateOf(Post("Other", "https://lamps.example/other/")));
    }

    [Fact]
    public void APostWithoutSources_ReachesMemoryWithItsAddress_AndIsNotCalledProof()
    {
        _articles.AddPost(Post());
        LibraryProject books = _store.CreateProject("Books");
        for (int i = 0; i < 8; i++)
        {
            _store.AddMarkdownItem(books.Id, "Book " + i, $"Chapter {i}. Canal lamps are mentioned here with subject {i} and harbour tax {i * 7}.", LibraryItemKind.Source);
        }

        GeometricMemoryQueryResult found = Query();
        Assert.Contains(found.Hits.Take(3), h => h.Publication?.Url == Address);
        Assert.Contains("Published post by the author, 2026-03-04: " + Address, found.Markdown);
        Assert.Contains("not independent proof", found.Markdown);
        Assert.DoesNotContain("model-made", found.Markdown);
    }

    [Fact]
    public void AMentionedTranslation_TakesOnePlace()
    {
        _articles.AddPost(Post("Canal lamps", Address, language: "nl"));
        _articles.AddPost(Post("Lamps on the canal", Address + "?lang=en", of: Address));
        Assert.Single(Query().Hits, h => h.Publication is not null);
    }

    [Fact]
    public void ATextThatLinksToAPost_BringsThePostAlong()
    {
        _articles.AddPost(Post());
        SessionSource source = Assert.Single(LibraryMentionFinder.FindForArticle(
            _store, "As I wrote before: " + Address, [], "Plan", "As I wrote before: " + Address));
        Assert.Equal(Address, source.Url);
        Assert.NotNull(source.Publication);

        var bag = new SessionSourceBag();
        bag.TryAdd(source);
        string prompt = bag.FormatSourcesMarkdown(10_000);
        Assert.Contains(PublishedPosts.Line(source.Publication!), prompt);
        Assert.Contains("not independent proof", prompt);
    }

    [Fact]
    public void PostsReachTheChecks_AlsoWhenTheProjectIsFullOfOtherTexts_ButNotFromAPrivateProject()
    {
        LibraryItemRef post = _articles.AddPost(Post())!;
        SessionSource found = Assert.Single(PublishedPosts.Find(_store, Subject, 3, []));
        BlogCheckBasis facts = BlogCheckBases.WithPosts(BlogCheckBases.Facts("Plan", "Other text.", []), [found], Subject);
        Assert.Equal(["S1", "P1"], facts.Texts.Select(t => t.Id));
        Assert.True(facts.Texts[1].IsOwnPost);
        Assert.Contains(BlogCheckBases.Thinking(_store, Subject, 20_000, []).Texts, t => t.IsOwnPost);
        Assert.DoesNotContain(BlogCheckBases.Thinking(_store, Subject, 20_000, [post.ItemId]).Texts, t => t.IsOwnPost);

        _store.SetProjectSharing(post.ProjectId, ProjectSharing.ThisProjectOnly);
        Assert.Empty(PublishedPosts.Find(_store, Subject, 3, []));
        Assert.Empty(Query().Hits);
    }

    [Fact]
    public void WithALanguage_OnlyPostsInThatLanguageServeAsExamples()
    {
        _articles.AddPost(Post("Lampen", Address, "Lampen langs het kanaal branden op olie.", "nl"));
        _articles.AddPost(Post("Lamps", Address + "?lang=en", of: Address));
        SessionSource one = Assert.Single(PublishedPosts.Find(_store, "Something about bread.", 3, [], "nl"));
        Assert.Equal("Lampen", one.Title);
    }

    [Fact]
    public void HelpWithARemark_ShowsAPostAsYourOwn_AlsoWhenTheWebFindsIt()
    {
        _articles.AddPost(Post());
        BlogSupport fromLibrary = Assert.Single(BlogSupportFinder.FromLibrary(_store, Subject, []));
        Assert.Equal("your own published post", fromLibrary.Where);
        Assert.Equal(Address, fromLibrary.Url);

        BlogSupport Web(string url) => new("W1", "Page", "Text", "web page", new SessionSource("Page", SessionSourceKind.Url, "Text", url: url));
        var marked = BlogSupportFinder.MarkOwnPosts(_store, [Web("http://www.lamps.example/canal-lamps"), Web("https://other.example/")]);
        Assert.Equal(["your own published post", "web page"], marked.Select(m => m.Where));
    }

    [Fact]
    public async Task AFactsCheckWithOnlyOwnPosts_SaysSo_AndPointsToHelp()
    {
        _articles.AddPost(Post());
        var prompts = new List<string>();
        var session = new BlogPostService(new AppSettings(), "Plan", "# Plan\n\n" + Subject, factory: (_, _) => new Fake(prompts));
        session.StartFromDocument();
        BlogCheckReport report = await session.RunCheckAsync(
            BlogCheckKind.Facts,
            BlogCheckBases.WithPosts(new BlogCheckBasis([]), PublishedPosts.Find(_store, Subject, 3, []), Subject));
        Assert.Contains("whale oil", Assert.Single(prompts));
        Assert.Contains("do not prove a fact", report.Message);
        Assert.Contains("Find a source or solution", report.Message);
    }

    private sealed class Fake(List<string> prompts) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            prompts.Add(systemPrompt + "\n" + userPrompt);
            return Task.FromResult("<no_findings/>");
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
