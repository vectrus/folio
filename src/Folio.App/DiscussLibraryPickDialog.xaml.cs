using System.Windows;
using System.Windows.Input;
using Folio.App.Library;

namespace Folio.App;

public partial class DiscussLibraryPickDialog : Window
{
    private readonly LibraryStore _store;

    public string? SelectedProjectId { get; private set; }
    public string? SelectedItemId { get; private set; }
    public string? SelectedTitle { get; private set; }
    public string? SelectedMarkdown { get; private set; }

    public DiscussLibraryPickDialog()
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _store = LibraryStore.FromSettings();
        _store.EnsureInitialized();

        var projects = _store.ListProjects();
        ProjectCombo.ItemsSource = projects;
        if (projects.Count > 0)
        {
            ProjectCombo.SelectedIndex = 0;
        }
    }

    private void ProjectCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ItemList.ItemsSource = null;
        if (ProjectCombo.SelectedItem is not LibraryProject project)
        {
            return;
        }

        ItemList.ItemsSource = project.Items
            .Where(i => !i.IsCompanionCopy)
            .OrderByDescending(i => i.CreatedUtc)
            .ToList();
        if (ItemList.Items.Count > 0)
        {
            ItemList.SelectedIndex = 0;
        }
    }

    private void ItemList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => TryAccept();

    private void Ok_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void TryAccept()
    {
        if (ProjectCombo.SelectedItem is not LibraryProject project ||
            ItemList.SelectedItem is not LibraryItem item)
        {
            MessageBox.Show(this, "Select a project and a library item.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            SelectedMarkdown = _store.ReadItemMarkdown(project.Id, item.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        SelectedProjectId = project.Id;
        SelectedItemId = item.Id;
        SelectedTitle = item.Title;
        DialogResult = true;
        Close();
    }
}
