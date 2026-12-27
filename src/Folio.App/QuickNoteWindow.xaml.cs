using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;

namespace Folio.App;

public partial class QuickNoteWindow : Window
{
    private readonly QuickNoteStore _notes;
    private readonly Action<string, string?> _openMarkdown;
    private bool _uiReady;
    private bool _allowClose;
    private bool _suppressSelection;
    private string? _editingItemId;
    private string _loadedTitle = string.Empty;
    private string _loadedBody = string.Empty;

    public QuickNoteArticleIdea? ArticleIdea { get; private set; }

    public QuickNoteWindow(
        Action<string, string?> openMarkdown,
        string? seedBody = null,
        QuickNoteStore? notes = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _openMarkdown = openMarkdown ?? throw new ArgumentNullException(nameof(openMarkdown));
        _notes = notes ?? QuickNoteStore.FromSettings();
        _uiReady = true;

        ReloadNotes();
        StartNewNote(seedBody);
        if (!string.IsNullOrWhiteSpace(seedBody))
        {
            _loadedBody = string.Empty;
        }

        StatusText.Text = "Type a note and save it. Later, Use as article idea opens an unpublished blog draft.";
        Loaded += (_, _) => BodyBox.Focus();
    }

    private bool IsDirty =>
        !string.Equals(TitleBox.Text ?? string.Empty, _loadedTitle, StringComparison.Ordinal)
        || !string.Equals(BodyBox.Text ?? string.Empty, _loadedBody, StringComparison.Ordinal);

    private void ReloadNotes(string? selectId = null)
    {
        _suppressSelection = true;
        try
        {
            var notes = _notes.ListNotes();
            NoteList.ItemsSource = notes;
            if (!string.IsNullOrWhiteSpace(selectId))
            {
                var match = notes.FirstOrDefault(n =>
                    string.Equals(n.ItemId, selectId, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    NoteList.SelectedItem = match;
                }
            }
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void StartNewNote(string? seedBody = null)
    {
        _editingItemId = null;
        TitleBox.Text = string.Empty;
        BodyBox.Text = seedBody ?? string.Empty;
        _loadedTitle = TitleBox.Text;
        _loadedBody = BodyBox.Text;
        _suppressSelection = true;
        try
        {
            NoteList.SelectedItem = null;
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void LoadNote(QuickNoteRecord note)
    {
        _editingItemId = note.ItemId;
        TitleBox.Text = note.Title;
        BodyBox.Text = note.Body;
        _loadedTitle = TitleBox.Text ?? string.Empty;
        _loadedBody = BodyBox.Text ?? string.Empty;
    }

    private bool ConfirmLeaveDirty()
    {
        if (!IsDirty)
        {
            return true;
        }

        var result = MessageBox.Show(
            this,
            "This note has unsaved changes. Save them first?",
            "Folio",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Cancel)
        {
            return false;
        }

        if (result == MessageBoxResult.Yes)
        {
            return TrySave();
        }

        return true;
    }

    private bool TrySave()
    {
        string? refuse = QuickNoteStore.RefuseIfEmpty(BodyBox.Text);
        if (refuse is not null)
        {
            StatusText.Text = refuse;
            MessageBox.Show(this, refuse, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        try
        {
            var saved = _notes.Save(TitleBox.Text, BodyBox.Text ?? string.Empty, _editingItemId);
            _editingItemId = saved.ItemId;
            _loadedTitle = saved.Title;
            _loadedBody = saved.Body;
            TitleBox.Text = saved.Title;
            BodyBox.Text = saved.Body;
            _loadedTitle = TitleBox.Text ?? string.Empty;
            _loadedBody = BodyBox.Text ?? string.Empty;
            ReloadNotes(saved.ItemId);
            StatusText.Text = $"Saved \"{saved.Title}\" in the Article ideas library.";
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private QuickNoteRecord? CurrentSavedNote()
    {
        if (string.IsNullOrWhiteSpace(_editingItemId))
        {
            return null;
        }

        return _notes.ListNotes().FirstOrDefault(n =>
            string.Equals(n.ItemId, _editingItemId, StringComparison.OrdinalIgnoreCase));
    }

    private void NoteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _suppressSelection)
        {
            return;
        }

        if (NoteList.SelectedItem is not QuickNoteRecord note)
        {
            return;
        }

        if (string.Equals(note.ItemId, _editingItemId, StringComparison.OrdinalIgnoreCase) && !IsDirty)
        {
            return;
        }

        if (!ConfirmLeaveDirty())
        {
            _suppressSelection = true;
            try
            {
                if (!string.IsNullOrWhiteSpace(_editingItemId))
                {
                    ReloadNotes(_editingItemId);
                }
                else
                {
                    NoteList.SelectedItem = null;
                }
            }
            finally
            {
                _suppressSelection = false;
            }

            return;
        }

        LoadNote(note);
        StatusText.Text = $"Opened \"{note.Title}\".";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeaveDirty())
        {
            return;
        }

        StartNewNote();
        StatusText.Text = "New note. Type, then Save.";
        BodyBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => TrySave();

    private void Article_Click(object sender, RoutedEventArgs e)
    {
        if (IsDirty || string.IsNullOrWhiteSpace(_editingItemId))
        {
            if (!TrySave())
            {
                return;
            }
        }

        var note = CurrentSavedNote();
        if (note is null)
        {
            StatusText.Text = "Save the note before using it as an article idea.";
            return;
        }

        ArticleIdea = new QuickNoteArticleIdea(note.Title, note.Body);
        _allowClose = true;
        DialogResult = true;
        Close();
    }

    private void OpenTab_Click(object sender, RoutedEventArgs e)
    {
        if (IsDirty || string.IsNullOrWhiteSpace(_editingItemId))
        {
            if (!TrySave())
            {
                return;
            }
        }

        var note = CurrentSavedNote();
        if (note is null)
        {
            StatusText.Text = "Save the note before opening it as a tab.";
            return;
        }

        _openMarkdown(note.Body, note.Title);
        StatusText.Text = $"Opened \"{note.Title}\" as a tab.";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_editingItemId))
        {
            StatusText.Text = "Select a saved note to delete.";
            return;
        }

        var confirm = MessageBox.Show(
            this,
            "Delete this saved note from the library?",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _notes.Delete(_editingItemId);
            StartNewNote();
            ReloadNotes();
            StatusText.Text = "Note deleted.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeaveDirty())
        {
            return;
        }

        _allowClose = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose && DialogResult != true && IsDirty)
        {
            if (!ConfirmLeaveDirty())
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnClosing(e);
    }
}

public sealed class QuickNoteArticleIdea
{
    public QuickNoteArticleIdea(string title, string body)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Untitled note" : title.Trim();
        Body = body ?? string.Empty;
    }

    public string Title { get; }
    public string Body { get; }
}
