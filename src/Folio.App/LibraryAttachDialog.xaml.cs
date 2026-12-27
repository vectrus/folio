using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;

namespace Folio.App;

public partial class LibraryAttachDialog : Window
{
    private readonly LibraryStore _store;
    private readonly int _documentLength;
    private readonly int _maxInput;

    public bool IncludeLibrary { get; private set; }
    public string? SelectedProjectId { get; private set; }
    public IReadOnlyList<string> SelectedItemIds { get; private set; } = Array.Empty<string>();

    public LibraryAttachDialog(int documentLength, int maxInputCharacters)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _documentLength = Math.Max(0, documentLength);
        _maxInput = Math.Max(1, maxInputCharacters);
        _store = LibraryStore.FromSettings();

        var projects = _store.ListProjects();
        ProjectCombo.ItemsSource = projects;
        if (projects.Count > 0)
        {
            ProjectCombo.SelectedIndex = 0;
        }

        IncludeCheck.IsChecked = projects.Count > 0;
        Include_Changed(this, new RoutedEventArgs());
    }

    private void Include_Changed(object sender, RoutedEventArgs e)
    {
        bool on = IncludeCheck.IsChecked == true;
        ProjectCombo.IsEnabled = on;
        ItemList.IsEnabled = on;
        UpdateBudget();
    }

    private void ProjectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ItemList.Items.Clear();
        if (ProjectCombo.SelectedItem is not LibraryProject project)
        {
            UpdateBudget();
            return;
        }

        foreach (var item in project.Items.Where(i => !i.IsCompanionCopy).OrderByDescending(i => i.CreatedUtc))
        {
            ItemList.Items.Add(new ListBoxItem
            {
                Content = item.DisplayLabel,
                Tag = item.Id,
                IsSelected = true,
            });
        }

        UpdateBudget();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        ItemList.SelectAll();
        UpdateBudget();
    }

    private void UpdateBudget()
    {
        int remaining = Math.Max(0, _maxInput - _documentLength);
        BudgetText.Text =
            $"Document {_documentLength:N0} chars · max {_maxInput:N0} · ~{remaining:N0} left for library + web search.";
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        IncludeLibrary = IncludeCheck.IsChecked == true;
        if (!IncludeLibrary)
        {
            SelectedProjectId = null;
            SelectedItemIds = Array.Empty<string>();
            DialogResult = true;
            Close();
            return;
        }

        if (ProjectCombo.SelectedItem is not LibraryProject project)
        {
            MessageBox.Show(this, "Create or select a library project first (Library → Library…).", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedProjectId = project.Id;
        SelectedItemIds = ItemList.SelectedItems
            .OfType<ListBoxItem>()
            .Select(i => i.Tag as string)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .ToList();

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
