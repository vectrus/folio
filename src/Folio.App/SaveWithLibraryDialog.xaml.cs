using System.IO;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>
/// Save a new/untitled document to disk, optionally into a linked project workspace
/// and registered in the library catalog.
/// </summary>
public partial class SaveWithLibraryDialog : Window
{
    private readonly LibraryStore _store;
    private readonly string _markdown;
    private readonly LibraryItemKind _kind;

    private readonly Folio.App.Ingest.ImportedAssets? _assets;

    public string? SavedFilePath { get; private set; }

    /// <summary>The text as written to the file (figure links point at the copied images folder).</summary>
    public string? SavedMarkdown { get; private set; }
    public LibraryItem? SavedLibraryItem { get; private set; }
    public string? SavedProjectName { get; private set; }

    public SaveWithLibraryDialog(
        string suggestedFileName,
        string markdown,
        LibraryItemKind kind = LibraryItemKind.Source,
        string? preferredProjectId = null,
        Folio.App.Ingest.ImportedAssets? assets = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _assets = assets;
        _store = LibraryStore.FromSettings();
        _markdown = markdown ?? string.Empty;
        _kind = kind;

        string name = string.IsNullOrWhiteSpace(suggestedFileName) ? "Untitled.md" : suggestedFileName.Trim();
        if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
            !name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
        {
            name += ".md";
        }

        FileNameBox.Text = name;
        ReloadProjects(preferredProjectId);
        RefreshStatus();
    }

    private void ReloadProjects(string? selectId = null)
    {
        var projects = _store.ListProjects().ToList();
        projects.Insert(0, new LibraryProject { Id = string.Empty, Name = "(No library project)" });
        ProjectCombo.ItemsSource = projects;

        if (!string.IsNullOrWhiteSpace(selectId))
        {
            var match = projects.FirstOrDefault(p =>
                string.Equals(p.Id, selectId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                ProjectCombo.SelectedItem = match;
                ApplyProjectFolder(match);
                return;
            }
        }

        var withFolder = projects.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.WorkspaceRootPath));
        ProjectCombo.SelectedItem = withFolder ?? projects[0];
        if (ProjectCombo.SelectedItem is LibraryProject selected)
        {
            ApplyProjectFolder(selected);
        }
    }

    private void ProjectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProjectCombo.SelectedItem is LibraryProject project)
        {
            ApplyProjectFolder(project);
        }

        RefreshStatus();
    }

    private void ApplyProjectFolder(LibraryProject project)
    {
        if (!string.IsNullOrWhiteSpace(project.WorkspaceRootPath))
        {
            FolderBox.Text = project.WorkspaceRootPath;
            AddToLibraryCheck.IsChecked = true;
            AddToLibraryCheck.IsEnabled = !string.IsNullOrWhiteSpace(project.Id);
            return;
        }

        if (string.IsNullOrWhiteSpace(FolderBox.Text))
        {
            FolderBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        AddToLibraryCheck.IsEnabled = !string.IsNullOrWhiteSpace(project.Id);
        if (string.IsNullOrWhiteSpace(project.Id))
        {
            AddToLibraryCheck.IsChecked = false;
        }
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        string? name = SaveToLibraryDialog.PromptText(this, "New library project", "Project name:", "New project");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        string? folder = null;
        var askFolder = MessageBox.Show(
            this,
            "Link a working folder for this project now? (e.g. a folder under Documents)",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (askFolder == MessageBoxResult.Yes)
        {
            folder = BrowseForFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Choose project working folder");
            if (folder is null)
            {
                return;
            }
        }

        var project = _store.CreateProject(name, workspaceRootPath: folder);
        ReloadProjects(project.Id);
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        string? start = FolderBox.Text;
        if (string.IsNullOrWhiteSpace(start) || !Directory.Exists(start))
        {
            start = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        string? folder = BrowseForFolder(start, "Choose save folder");
        if (folder is not null)
        {
            FolderBox.Text = folder;
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        var project = ProjectCombo.SelectedItem as LibraryProject;
        bool hasProject = project is not null && !string.IsNullOrWhiteSpace(project.Id);
        string folder = FolderBox.Text?.Trim() ?? string.Empty;

        if (!hasProject)
        {
            StatusText.Text = "File will be saved to the chosen folder only (not registered in the library).";
            return;
        }

        bool linked = !string.IsNullOrWhiteSpace(project!.WorkspaceRootPath);
        string linkNote = linked
            ? $"Linked workspace: {project.WorkspaceRootPath}"
            : "Project has no linked folder yet — you can still save here and add to the library.";

        StatusText.Text = AddToLibraryCheck.IsChecked == true
            ? $"Will save under:\n{folder}\nand add to library project \"{project.Name}\".\n{linkNote}"
            : $"Will save under:\n{folder}\n(library registration off)";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string fileName = FileNameBox.Text?.Trim() ?? string.Empty;
        string folder = FolderBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            MessageBox.Show(this, "Enter a file name.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(folder))
        {
            MessageBox.Show(this, "Choose a save folder.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not create folder:\n{ex.Message}", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine(folder, Path.GetFileName(fileName)));
            if (!fullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                !fullPath.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
            {
                fullPath += ".md";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Invalid path:\n{ex.Message}", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (File.Exists(fullPath) &&
            MessageBox.Show(
                this,
                $"{Path.GetFileName(fullPath)} already exists in this folder. Overwrite it?",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.Yes) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            string text = _assets?.CopyForSave(_markdown, fullPath) ?? _markdown;
            File.WriteAllText(fullPath, text);
            SavedMarkdown = text;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save file:\n{ex.Message}", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        SavedFilePath = fullPath;

        var project = ProjectCombo.SelectedItem as LibraryProject;
        bool addToLibrary = AddToLibraryCheck.IsChecked == true
            && project is not null
            && !string.IsNullOrWhiteSpace(project.Id);

        if (addToLibrary)
        {
            try
            {
                // If the project had no workspace yet, link the folder we just used.
                if (string.IsNullOrWhiteSpace(project!.WorkspaceRootPath))
                {
                    _store.SetProjectWorkspaceRoot(project.Id, folder);
                }

                SavedLibraryItem = _store.AddMarkdownItem(
                    project.Id,
                    Path.GetFileNameWithoutExtension(fullPath),
                    _markdown,
                    _kind,
                    sourceHint: fullPath,
                    createdBy: LibraryCreatedBy.User,
                    assets: _assets);
                SavedProjectName = project.Name;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"File was saved, but library registration failed:\n{ex.Message}",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static string? BrowseForFolder(string initialDirectory, string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            InitialDirectory = initialDirectory,
        };

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
