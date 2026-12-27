using System.Windows;
using System.Windows.Input;
using Folio.App.Library;

namespace Folio.App;

public partial class QuickNotePickDialog : Window
{
    public QuickNoteRecord? SelectedNote { get; private set; }

    public QuickNotePickDialog(QuickNoteStore? notes = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        var store = notes ?? QuickNoteStore.FromSettings();
        var list = store.ListNotes();
        NoteList.ItemsSource = list;
        if (list.Count > 0)
        {
            NoteList.SelectedIndex = 0;
        }
    }

    private void NoteList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => TryAccept();

    private void Ok_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void TryAccept()
    {
        if (NoteList.SelectedItem is not QuickNoteRecord note)
        {
            MessageBox.Show(this, "Save a quick note first, then pick it here.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedNote = note;
        DialogResult = true;
        Close();
    }
}
