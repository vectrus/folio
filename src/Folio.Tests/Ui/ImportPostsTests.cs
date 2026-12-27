using System.Windows;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.Tests.Ingest;

namespace Folio.Tests.Ui;

/// <summary>From an invented website to the prompt of the four checks. The website and every model are fakes.</summary>
public sealed class ImportPostsTests : IDisposable
{
    private readonly string _root = WpfTestHost.TempFolder("Folio-importposts-");
    private readonly List<string> _prompts = [];

    public ImportPostsTests()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.Save();
        ImportPostsDialog.FetcherForTests = new WebsitePostReaderTests.Site(WebsitePostReaderTests.Lamps());
        BlogWindow.ClientFactoryForTests = (_, _) => new Fake(_prompts);
        BlogWindow.CloseAnswerForTests = MessageBoxResult.No;
    }

    public void Dispose()
    {
        ImportPostsDialog.FetcherForTests = null;
        BlogWindow.ClientFactoryForTests = null;
        BlogWindow.CloseAnswerForTests = null;
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void ThePersonChooses_TheRestStaysOut_AndASecondImportAddsOnlyThat() => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        var articles = new ArticleStore(LibraryStore.FromSettings());
        var dialog = new ImportPostsDialog(articles);
        dialog.Show();
        dialog.SiteBox.Text = "lamps.example";
        await dialog.FindAsync();
        Assert.Contains("3 posts found, 3 new", dialog.StatusText.Text);
        Assert.Contains("gone", dialog.StatusText.Text);
        Assert.Contains("Import from URL", dialog.StatusText.Text);
        Assert.Equal(3, dialog.PostList.SelectedItems.Count);
        dialog.PostList.SelectedItems.Remove(dialog.PostList.Items[0]);
        await dialog.AddAsync();
        Assert.StartsWith("2 posts added", dialog.StatusText.Text);
        dialog.Close();

        dialog = new ImportPostsDialog(articles);
        dialog.Show();
        Assert.Equal("lamps.example", dialog.SiteBox.Text);
        await dialog.FindAsync();
        Assert.Contains("3 posts found, 1 new", dialog.StatusText.Text);
        await dialog.AddAsync();
        Assert.StartsWith("1 posts added", dialog.StatusText.Text);
        Assert.False(dialog.AddButton.IsEnabled);
        dialog.Close();
    });

    [Fact]
    public void AllFourChecksGetThePost() => BlogArticleFlowTests.RunWithDispatcher(async () =>
    {
        var articles = new ArticleStore(LibraryStore.FromSettings());
        foreach (var post in (await Folio.App.Ingest.WebsitePostReader.ReadAsync("lamps.example", ImportPostsDialog.FetcherForTests)).Posts)
        {
            articles.AddPost(post);
        }

        const string text = "# Zon\n\nEen lamp is geen zon, en een zon is geen lamp.";
        var window = new BlogWindow("Zon", text, _ => { });
        window.Prefill(ArticleInput.FromDocument("Zon", text));
        window.Show();
        await window.EditDocumentAsync();
        await window.RunChecksAsync(Enum.GetValues<BlogCheckKind>());
        Assert.Equal(4, _prompts.Count);
        Assert.All(_prompts, p => Assert.Contains("Een lamp is *geen* zon.", p));
        window.Close();
    });

    private sealed class Fake(List<string> prompts) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            prompts.Add(userPrompt);
            return Task.FromResult("<no_findings/>");
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
