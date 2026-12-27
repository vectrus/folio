using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;

namespace Folio.App;

public partial class SaveToLibraryDialog : Window
{
    private readonly LibraryStore _store;
    private readonly string _markdown;
    private readonly IReadOnlyList<string> _derivedFromItemIds;
    private readonly string? _createdBy;
    private readonly string? _sourceHint;

    public LibraryItem? SavedItem { get; private set; }
    public string? SavedProjectName { get; private set; }
    public string? SavedProjectId { get; private set; }

    public SaveToLibraryDialog(
        string title,
        string markdown,
        LibraryItemKind defaultKind,
        string? preferredProjectId = null,
        IReadOnlyList<string>? derivedFromItemIds = null,
        string? createdBy = null,
        string? sourceHint = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _store = LibraryStore.FromSettings();
        _markdown = markdown ?? string.Empty;
        _derivedFromItemIds = derivedFromItemIds?.ToList() ?? new List<string>();
        _createdBy = createdBy;
        _sourceHint = sourceHint;

        TitleBox.Text = string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim();
        foreach (LibraryItemKind kind in Enum.GetValues<LibraryItemKind>())
        {
            KindCombo.Items.Add(kind);
        }

        KindCombo.SelectedItem = defaultKind;
        ReloadProjects(preferredProjectId);
        StatusText.Text = $"Library: {_store.Root}";
    }

    private void ReloadProjects(string? selectId = null)
    {
        var projects = _store.ListProjects();
        ProjectCombo.ItemsSource = projects;
        if (projects.Count == 0)
        {
            ProjectCombo.SelectedIndex = -1;
            return;
        }

        if (!string.IsNullOrWhiteSpace(selectId))
        {
            var match = projects.FirstOrDefault(p =>
                string.Equals(p.Id, selectId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                ProjectCombo.SelectedItem = match;
                UpdateStatusForProject(match);
                return;
            }
        }

        ProjectCombo.SelectedIndex = 0;
        if (ProjectCombo.SelectedItem is LibraryProject first)
        {
            UpdateStatusForProject(first);
        }
    }

    private void UpdateStatusForProject(LibraryProject project)
    {
        StatusText.Text = string.IsNullOrWhiteSpace(project.WorkspaceRootPath)
            ? $"Library: {_store.Root}\nNo linked folder for this project."
            : $"Library: {_store.Root}\nWorkspace: {project.WorkspaceRootPath}";
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptText("New library project", "Project name:", "New project");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        string? folder = null;
        var ask = MessageBox.Show(
            this,
            "Link a working folder for this project? (e.g. under Documents)",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask == MessageBoxResult.Yes)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Choose project working folder",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(this) == true)
            {
                folder = dialog.FolderName;
            }
            else
            {
                return;
            }
        }

        var project = _store.CreateProject(name, workspaceRootPath: folder);
        ReloadProjects(project.Id);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectCombo.SelectedItem is not LibraryProject project)
        {
            MessageBox.Show(this, "Select or create a project first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var kind = KindCombo.SelectedItem is LibraryItemKind k ? k : LibraryItemKind.Other;
        var stored = _store.AddMarkdownItemDetailed(
            project.Id,
            TitleBox.Text,
            _markdown,
            kind,
            sourceHint: _sourceHint,
            derivedFromItemIds: _derivedFromItemIds,
            createdBy: _createdBy ?? LibraryCreatedBy.User);
        SavedItem = stored.Item;
        SavedProjectName = project.Name;
        SavedProjectId = project.Id;
        if (stored.Reused)
        {
            StatusText.Text = stored.Linked
                ? "This information is already in the library. Folio linked the existing copy."
                : "This information is already in the project. Folio reused the stored copy.";
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    internal static string? PromptText(Window owner, string title, string prompt, string defaultValue) =>
        PromptTextCore(owner, title, prompt, defaultValue);

    private string? PromptText(string title, string prompt, string defaultValue) =>
        PromptTextCore(this, title, prompt, defaultValue);

    private static string? PromptTextCore(Window owner, string title, string prompt, string defaultValue)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = owner,
            Width = 460,
            Height = 220,
            Background = System.Windows.Media.Brushes.WhiteSmoke,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
        };

        var box = new TextBox
        {
            Text = defaultValue,
            Height = 28,
            MinHeight = 28,
            Margin = new Thickness(24, 8, 24, 16),
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        string? result = null;
        var ok = new Button { Content = "OK", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsDefault = true, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0F, 0x76, 0x6E)), Foreground = System.Windows.Media.Brushes.White };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        ok.Click += (_, _) =>
        {
            result = box.Text;
            dialog.DialogResult = true;
            dialog.Close();
        };
        cancel.Click += (_, _) =>
        {
            dialog.DialogResult = false;
            dialog.Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(24, 0, 24, 16),
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(24, 24, 24, 0), FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        dialog.Content = panel;

        return dialog.ShowDialog() == true ? result : null;
    }
}
