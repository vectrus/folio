using System.ComponentModel;
using System.Windows;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Theme;

namespace Folio.App;

/// <summary>Adds the posts of the person's own website to the published articles. It never changes what is there.</summary>
public partial class ImportPostsDialog : Window
{
    internal static IWebPageFetcher? FetcherForTests { get; set; }

    private readonly ArticleStore _articles;
    private CancellationTokenSource? _cancel;

    public ImportPostsDialog(ArticleStore articles)
    {
        _articles = articles;
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        SiteBox.Text = articles.ListPlaces().FirstOrDefault(p => Uri.CheckHostName(p) == UriHostNameType.Dns && p.Contains('.')) ?? string.Empty;
        Loaded += (_, _) => SiteBox.Focus();
    }

    private async void Find_Click(object sender, RoutedEventArgs e) => await FindAsync();

    internal Task FindAsync() => RunAsync(async cancellation =>
    {
        PostList.ItemsSource = null;
        string site = SiteBox.Text;
        var progress = new Progress<string>(text =>
        {
            if (_cancel is not null)
            {
                StatusText.Text = text;
            }
        });
        WebsitePosts found = await Task.Run(() => WebsitePostReader.ReadAsync(site, FetcherForTests, progress, cancellation), cancellation);
        List<Row> rows = await Task.Run(() => found.Posts.Select(p => new Row(p, _articles.StateOf(p))).ToList(), cancellation);
        PostList.ItemsSource = rows;
        foreach (Row row in rows.Where(r => r.IsNew))
        {
            PostList.SelectedItems.Add(row);
        }

        int fresh = rows.Count(r => r.IsNew);
        string text = rows.Count == 0
            ? $"Folio read {found.PagesRead} pages and found no posts. A page counts as a post when it states its date of publication. " +
              "Use File → Import from URL for a single post."
            : $"{rows.Count} posts found, {fresh} new. Each language version counts as one. Clear a check mark to leave a post out.";
        if (rows.Any(r => r.State == PostState.Changed))
        {
            text += " Where the text differs, Folio keeps the text in your library. To get the one on the website, remove that article from the library and import again.";
        }

        if (found.Unread.Count > 0)
        {
            text += $"\nNot read: {string.Join("; ", found.Unread.Take(5).Select(u => $"{u.Url} ({u.Reason})"))}" +
                    (found.Unread.Count > 5 ? $" and {found.Unread.Count - 5} more." : string.Empty) +
                    " Try again, or use File → Import from URL.";
        }

        return text;
    });

    private async void Add_Click(object sender, RoutedEventArgs e) => await AddAsync();

    internal Task AddAsync() => RunAsync(async cancellation =>
    {
        // The oldest first, so the list in the library has the newest on top.
        List<WebsitePost> chosen = PostList.SelectedItems.Cast<Row>().Select(r => r.Post).OrderBy(p => p.Date).ToList();
        int added = await Task.Run(
            () => chosen.Count(p =>
            {
                cancellation.ThrowIfCancellationRequested();
                return _articles.AddPost(p) is not null;
            }),
            cancellation);
        PostList.ItemsSource = PostList.Items.Cast<Row>().Select(r => new Row(r.Post, _articles.StateOf(r.Post))).ToList();
        return $"{added} posts added to {ArticleStore.PublishedProjectName}. Research, Discuss, Red-team, Blog post, and memory search can use them now.";
    });

    private async Task RunAsync(Func<CancellationToken, Task<string>> work)
    {
        if (_cancel is not null)
        {
            return;
        }

        using var cancel = _cancel = new CancellationTokenSource();
        FindButton.IsEnabled = AddButton.IsEnabled = SiteBox.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        string text;
        try
        {
            text = await work(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            text = "Stopped.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("ImportPostsDialog", ex);
            text = ex.Message;
        }

        _cancel = null;
        StatusText.Text = text;
        BusyBar.Visibility = Visibility.Collapsed;
        FindButton.IsEnabled = SiteBox.IsEnabled = true;
        AddButton.IsEnabled = PostList.Items.Cast<Row>().Any(r => r.IsNew);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _cancel?.Cancel();
        base.OnClosing(e);
    }

    internal sealed record Row(WebsitePost Post, PostState State)
    {
        public bool IsNew => State == PostState.New;

        public string Title => Post.Title;

        public string Url => Post.Url;

        public string Detail =>
            $"{Post.Date.ToLocalTime():d MMM yyyy}" +
            (Post.Language.Length > 0 ? " · " + Post.Language : string.Empty) +
            (Post.TranslationOf is null ? string.Empty : " · translation") +
            State switch
            {
                PostState.InLibrary => " · in your library",
                PostState.Changed => " · in your library, with another text",
                _ => string.Empty,
            };
    }
}
