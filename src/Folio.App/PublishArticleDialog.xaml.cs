using System.Windows;
using Folio.App.Library;
using Folio.App.Theme;

namespace Folio.App;

public partial class PublishArticleDialog : Window
{
    private readonly ArticleStore _articles;
    private readonly LibraryItemRef _article;

    /// <summary>Where the article is after it was marked.</summary>
    public LibraryItemRef? Published { get; private set; }

    public PublishArticleDialog(ArticleStore articles, LibraryItemRef article, string title, string markdown, ArticlePublication? current = null)
    {
        _articles = articles;
        _article = article;
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        TitleText.Text = title;
        var places = articles.ListPlaces();
        PlaceBox.ItemsSource = places;
        PlaceBox.Text = current?.Place ?? places.FirstOrDefault() ?? string.Empty;
        UrlBox.Text = current?.Url ?? string.Empty;
        DateBox.SelectedDate = (current?.Date.LocalDateTime ?? DateTime.Today).Date;
        QuestionsWarning.Visibility = ArticleStore.HasOpenQuestions(markdown) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Publish_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Published = _articles.MarkPublished(
                _article,
                PlaceBox.Text,
                UrlBox.Text,
                new DateTimeOffset(DateBox.SelectedDate ?? DateTime.Today));
            DialogResult = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }
}
