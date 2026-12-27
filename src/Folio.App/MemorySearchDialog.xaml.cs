using System.Windows;
using System.Windows.Input;
using Folio.App.Library;

namespace Folio.App;

public partial class MemorySearchDialog : Window
{
    private readonly LibraryStore _store;
    private readonly GeometricMemoryStore _memory;
    private readonly MemoryLibraryStore _memoryLibrary;
    private readonly bool _pickForSession;
    private List<MemoryHitChoice> _hits = new();

    public MemorySearchDialog(string? initialQuery, bool pickForSession, bool openAdd = false)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        AddMemoryExpander.IsExpanded = openAdd;
        _pickForSession = pickForSession;
        _store = LibraryStore.FromSettings();
        _memory = GeometricMemoryStore.ForLibrary(_store);
        _memoryLibrary = new MemoryLibraryStore(_store);
        QueryBox.Text = initialQuery ?? string.Empty;
        AddSelectedButton.Content = pickForSession ? "Add selected" : "Open selected";
        Title = pickForSession ? "Search memory for this session" : "Search geometric memory";
        Loaded += async (_, _) =>
        {
            QueryBox.Focus();
            await RunSearchAsync();
        };
    }

    public IReadOnlyList<SessionSource> SelectedSources { get; private set; } = Array.Empty<SessionSource>();

    public GeometricMemoryNode? OpenedNode { get; private set; }

    private async void Search_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private async Task RunSearchAsync()
    {
        try
        {
            string query = (QueryBox.Text ?? string.Empty).Trim();
            await _memory.EnsureCurrentAsync(_store);
            GeometricMemoryQueryResult result = string.IsNullOrWhiteSpace(query)
                ? new GeometricMemoryQueryResult(
                    _memory.Load().Nodes
                        .OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                        .Take(40)
                        .Select(n => new GeometricMemoryHit(n, 0, n.Blurb, Sources: _memory.SourcesOf(_store, n), Publication: _memory.FactsFor(n.ItemId)?.Publication))
                        .ToList(),
                    string.Empty,
                    "Showing stored memory items.")
                : await _memory.QueryAsync(_store, query, maxCharacters: 20_000, topK: 16, mentionText: query, includeWeak: true);

            _hits = result.Hits.Select(h => new MemoryHitChoice(h)).ToList();
            HitList.ItemsSource = _hits;
            StatusText.Text = _hits.Count == 0
                ? "No memory hits. Add a note, book, or URL below, then search again."
                : $"{_hits.Count} hit(s). {result.Summary}";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void AddSelected_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void HitList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AcceptSelection();

    private void AcceptSelection()
    {
        var selected = HitList.SelectedItems.OfType<MemoryHitChoice>().ToList();
        if (selected.Count == 0 && HitList.SelectedItem is MemoryHitChoice one)
        {
            selected.Add(one);
        }

        if (selected.Count == 0)
        {
            StatusText.Text = "Select one or more memory hits first.";
            return;
        }

        if (!_pickForSession)
        {
            OpenedNode = selected[0].Hit.Node;
            DialogResult = true;
            Close();
            return;
        }

        SelectedSources = selected
            .Select(choice => SessionSourceIngest.FromMemoryHit(_store, choice.Hit, fullerText: true))
            .ToList();
        DialogResult = true;
        Close();
    }

    private async void SaveNote_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string body = (NoteBodyBox.Text ?? string.Empty).Trim();
            string? refuse = MemoryLibraryStore.RefuseIfEmpty(body);
            if (refuse is not null)
            {
                StatusText.Text = refuse;
                return;
            }

            string title = string.IsNullOrWhiteSpace(NoteTitleBox.Text)
                ? QuickNoteStore.DeriveTitle(null, body)
                : NoteTitleBox.Text.Trim();
            var before = _memoryLibrary.FindProject()?.Items.Count ?? 0;
            var item = _memoryLibrary.Save(title, body, LibraryItemKind.Note, "memory-note");
            bool restored = _memoryLibrary.LastSaveRestoredHidden;
            var after = _memoryLibrary.FindProject()?.Items.Count ?? 0;
            NoteBodyBox.Clear();
            QueryBox.Text = title;
            await RunSearchAsync();
            StatusText.Text = restored
                ? $"Restored \"{item.Title}\" to memory."
                : after > before
                    ? $"Saved \"{item.Title}\" to memory."
                    : $"\"{item.Title}\" is already in memory. Folio reused the stored copy.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickFilesAsync(this, saveToMemory: true, restoreHidden: true);
        if (added.Count == 0)
        {
            return;
        }

        QueryBox.Text = added[0].Title;
        await RunSearchAsync();
        StatusText.Text = $"{added.Count} file(s) are in memory. Existing copies are reused.";
        if (_pickForSession)
        {
            SelectedSources = added;
            DialogResult = true;
            Close();
        }
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        var added = await SessionSourceIngest.PickUrlAsync(this, saveToMemory: true, restoreHidden: true);
        if (added is null)
        {
            return;
        }

        QueryBox.Text = added.Title;
        await RunSearchAsync();
        StatusText.Text = $"\"{added.Title}\" is in memory. Existing copies are reused.";
        if (_pickForSession)
        {
            SelectedSources = new[] { added };
            DialogResult = true;
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    internal sealed class MemoryHitChoice
    {
        public MemoryHitChoice(GeometricMemoryHit hit)
        {
            Hit = hit;
        }

        public GeometricMemoryHit Hit { get; }

        public string DisplayLabel =>
            (Hit.Similarity > 0 ? $"{Hit.Similarity:0.000}  " : string.Empty) +
            $"{Hit.Node.Title}  ·  {Hit.Node.ProjectName}" +
            (Hit.Publication is { } post ? "  ·  your published post" + (post.Language is { } language ? ", " + language : string.Empty) : string.Empty) +
            (Hit.Sources?.Label is { } label ? "  ·  " + label : string.Empty);
    }
}
