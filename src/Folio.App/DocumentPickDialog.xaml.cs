using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Folio.App.Ai;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Theme;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>A document that someone chose: an open tab, a library item, or a file on disk.</summary>
public sealed record PickedDocument(
    string Title,
    string Markdown,
    LibraryItemRef? Library = null,
    string? FilePath = null,
    bool LocalOnly = false,
    string? TabKey = null)
{
    public SessionSource ToSource() => new(
        Title,
        Library is not null ? SessionSourceKind.Library : FilePath is not null ? SessionSourceKind.File : SessionSourceKind.Text,
        Markdown,
        hint: FilePath,
        libraryProjectId: Library?.ProjectId,
        libraryItemId: Library?.ItemId,
        localOnly: LocalOnly);
}

/// <summary>One list with open tabs and all library items, for every place that asks for a document.</summary>
public partial class DocumentPickDialog : Window
{
    private sealed record Row(string Title, string Origin, DiscussTabSnapshot? Tab, LibraryItemRef? Item, bool LocalOnly);

    private readonly LibraryStore _store = LibraryStore.FromSettings();
    private readonly List<Row> _rows = [];
    private readonly bool _several;

    public IReadOnlyList<PickedDocument> Picked { get; private set; } = [];

    public DocumentPickDialog(string heading, string hint, bool several, IReadOnlyList<DiscussTabSnapshot>? openTabs = null)
    {
        _several = several;
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        HeadingText.Text = heading;
        HintText.Text = hint;
        DocumentList.SelectionMode = several ? SelectionMode.Extended : SelectionMode.Single;
        foreach (DiscussTabSnapshot tab in openTabs ?? [])
        {
            bool localOnly = tab.Library is { } known &&
                             _store.GetProject(known.ProjectId)?.Sharing == ProjectSharing.LocalModelsOnly;
            _rows.Add(new Row(tab.Title, "Open tab", tab, tab.Library, localOnly));
        }

        var items = _store.ListProjects()
            .SelectMany(p => p.Items.Where(i => !i.IsCompanionCopy && !i.IsLink).Select(i => (Project: p, Item: i)))
            .OrderByDescending(x => x.Item.CreatedUtc);
        foreach (var (project, item) in items)
        {
            string status = item.IsArticle ? " · " + item.ArticleLabel : string.Empty;
            _rows.Add(new Row(
                item.Title,
                $"{project.Name} · {LibraryKindLabelConverter.Label(item.Kind)}{status} · {item.CreatedUtc.ToLocalTime():d MMM yyyy}",
                null,
                new LibraryItemRef(project.Id, item.Id),
                project.Sharing == ProjectSharing.LocalModelsOnly));
        }

        Filter();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Filter()
    {
        string[] words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        DocumentList.ItemsSource = _rows
            .Where(r => words.All(w =>
                r.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
                r.Origin.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        ChooseButton.IsEnabled = DocumentList.SelectedItems.Count > 0;
        StatusText.Text = DocumentList.Items.Count == 0
            ? "Nothing matches. You can also choose a file on disk."
            : _several ? "Hold Ctrl to choose more than one." : string.Empty;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Filter();

    private void DocumentList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ChooseButton.IsEnabled = DocumentList.SelectedItems.Count > 0;

    private void DocumentList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DocumentList.SelectedItem is not null)
        {
            Accept();
        }
    }

    private void Choose_Click(object sender, RoutedEventArgs e) => Accept();

    private void Accept()
    {
        try
        {
            Picked = DocumentList.SelectedItems.Cast<Row>()
                .Select(row => new PickedDocument(
                    row.Title,
                    row.Tab?.Markdown ?? _store.ReadItemMarkdown(row.Item!.ProjectId, row.Item.ItemId),
                    row.Item,
                    LocalOnly: row.LocalOnly,
                    TabKey: row.Tab?.Key))
                .ToList();
            DialogResult = Picked.Count > 0;
        }
        catch (Exception ex)
        {
            CrashLog.Write("DocumentPickDialog", ex);
            StatusText.Text = ex.Message;
        }
    }

    private async void File_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a file",
            Filter = "Documents|*.md;*.markdown;*.txt;*.docx;*.pdf|All files|*.*",
            Multiselect = _several,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        IsEnabled = false;
        try
        {
            var picked = new List<PickedDocument>();
            foreach (string path in dialog.FileNames)
            {
                picked.Add(await ReadFileAsync(path));
            }

            Picked = picked;
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Stopped.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("DocumentPickDialog", ex);
            StatusText.Text = ex.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private async Task<PickedDocument> ReadFileAsync(string path)
    {
        if (!DocumentIngestService.IsImportableExtension(path))
        {
            string text = MarkdownFileReader.DecodeText(await File.ReadAllBytesAsync(path));
            return new PickedDocument(Path.GetFileNameWithoutExtension(path), text, FilePath: path);
        }

        DocumentIngestResult result = await ImportProgressWindow.RunAsync(
            this,
            $"Reading {Path.GetFileName(path)}",
            (progress, token) => DocumentIngestService.IngestAsync(path, progress, token));
        return result.Success && !string.IsNullOrWhiteSpace(result.Markdown)
            ? new PickedDocument(Path.GetFileNameWithoutExtension(path), result.Markdown!, FilePath: path)
            : throw new InvalidOperationException(result.ErrorMessage ?? "This file holds no text.");
    }
}
