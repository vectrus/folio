using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App;

public partial class LinkSearchDialog : Window
{
    private readonly bool _saveToMemory;
    private List<LinkHitChoice> _hits = new();
    private CancellationTokenSource? _search;

    public LinkSearchDialog(string? initialQuery, bool saveToMemory)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _saveToMemory = saveToMemory;
        QueryBox.Text = initialQuery ?? string.Empty;
        SessionWindowSupport.FillSearchProviders(ProviderCombo, AppSettings.Load());
        Closed += (_, _) => _search?.Cancel();
        Loaded += (_, _) => QueryBox.Focus();
    }

    public IReadOnlyList<SessionSource> AddedSources { get; private set; } = Array.Empty<SessionSource>();
    public IReadOnlyList<WebSearchHit> FurtherReading { get; private set; } = Array.Empty<WebSearchHit>();
    public string SearchMarkdown { get; private set; } = string.Empty;

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_search is not null)
        {
            _search.Cancel();
            return;
        }

        string query = (QueryBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            StatusText.Text = "Type a search query first.";
            return;
        }

        // Books can take a while. Enter must not stop the search by accident.
        using var search = _search = new CancellationTokenSource();
        SearchButton.Content = "Stop";
        SearchButton.IsDefault = false;
        StatusText.Text = "Searching…";
        try
        {
            var settings = AppSettings.Load();
            var kind = ProviderCombo.SelectedItem is WebSearchProviderKind selected
                ? selected
                : WebSearchProviderKind.Both;
            var result = await new WebSearchService(settings).SearchWebOrBooksAsync(
                kind,
                new[] { query },
                maxResultsPerQuery: 8,
                status => StatusText.Text = status,
                search.Token);
            SearchMarkdown = result.Markdown;
            _hits = result.Hits.Select(h => new LinkHitChoice(h)).ToList();
            HitList.ItemsSource = _hits;
            StatusText.Text = _hits.Count == 0
                ? result.StatusSummary
                : $"{result.StatusSummary} Select what you want to add.";
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
            StatusText.Text = "Stopped. Search again, with other words or another provider if you like.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            _search = null;
            SearchButton.Content = "Search";
            SearchButton.IsDefault = true;
        }
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedHits();
        if (selected.Count == 0)
        {
            StatusText.Text = "Select one or more links first.";
            return;
        }

        FurtherReading = selected;
        DialogResult = true;
        Close();
    }

    private async void AddSources_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedHits();
        if (selected.Count == 0)
        {
            StatusText.Text = "Select one or more links first.";
            return;
        }

        var added = new List<SessionSource>();
        foreach (var hit in selected)
        {
            var source = await SessionSourceIngest.FromHitAsync(this, hit, _saveToMemory);
            if (source is not null)
            {
                added.Add(source);
            }
        }

        AddedSources = added;
        FurtherReading = selected;
        if (added.Count == 0 && selected.Count > 0)
        {
            StatusText.Text = "The pages could not be read. You can still keep the links as further reading.";
            return;
        }

        DialogResult = true;
        Close();
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void HitList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        if (HitList.SelectedItem is not LinkHitChoice choice || string.IsNullOrWhiteSpace(choice.Hit.Url))
        {
            StatusText.Text = "Select a link to open.";
            return;
        }

        try
        {
            if (!ExternalLinks.TryOpen(choice.Hit.Url))
            {
                throw new InvalidOperationException("Folio opens web addresses only: " + choice.Hit.Url);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private List<WebSearchHit> SelectedHits()
    {
        var selected = HitList.SelectedItems.OfType<LinkHitChoice>().Select(c => c.Hit).ToList();
        if (selected.Count == 0 && HitList.SelectedItem is LinkHitChoice one)
        {
            selected.Add(one.Hit);
        }

        return selected;
    }

    private sealed class LinkHitChoice
    {
        public LinkHitChoice(WebSearchHit hit)
        {
            Hit = hit;
        }

        public WebSearchHit Hit { get; }

        public string DisplayLabel =>
            string.IsNullOrWhiteSpace(Hit.Title)
                ? Hit.Url
                : Hit.BookText.Length > 0
                    ? $"{Hit.Title}  ·  {Hit.Snippet}  ·  {Hit.Url}"
                    : $"{Hit.Title}  ·  {Hit.Url}";
    }
}
