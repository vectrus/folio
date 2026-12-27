using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Theme;

namespace Folio.App;

public partial class LibraryWindow : Window
{
    public static readonly DependencyProperty ShowItemDatesProperty =
        DependencyProperty.Register(nameof(ShowItemDates), typeof(bool), typeof(LibraryWindow), new PropertyMetadata(true));

    private readonly LibraryStore _store;
    private readonly Action<string, string?> _openMarkdown;

    /// <summary>Opens an item in a tab that knows where it came from, so Save overwrites it.</summary>
    public Action<string, string, LibraryItemRef>? OpenLibraryItem { get; init; }

    private readonly Action<string, string, string, string>? _discussMarkdown;

    public bool ShowItemDates
    {
        get => (bool)GetValue(ShowItemDatesProperty);
        set => SetValue(ShowItemDatesProperty, value);
    }

    public LibraryWindow(
        Action<string, string?> openMarkdown,
        Action<string, string, string, string>? discussMarkdown = null,
        LibraryStore? store = null)
    {
        InitializeComponent();
        DataContext = this;
        if (Application.Current is not null)
        {
            FolioTheme.Apply(this);
        }

        _openMarkdown = openMarkdown ?? throw new ArgumentNullException(nameof(openMarkdown));
        _discussMarkdown = discussMarkdown;
        _store = store ?? LibraryStore.FromSettings();
        _store.EnsureInitialized();
        Loaded += async (_, _) =>
        {
            try
            {
                await GeometricMemoryStore.ForLibrary(_store).EnsureCurrentAsync(_store);
            }
            catch
            {
                // Memory rebuild is best-effort; library browsing still works.
            }
        };

        HeadingText.ToolTip = $"Library catalog: {_store.Root}";
        RootText.ToolTip = HeadingText.ToolTip;
        ReloadProjects();
    }

    private void ReloadProjects(string? selectId = null)
    {
        var projects = _store.ListProjects();
        ProjectList.ItemsSource = projects;
        RootText.Text = $"{projects.Count} {(projects.Count == 1 ? "project" : "projects")} · {_store.Root}";
        if (projects.Count == 0)
        {
            ItemList.ItemsSource = null;
            WorkspaceText.Text = string.Empty;
            ProjectTitleText.Text = "Library";
            ShowEmpty("No projects yet", "Create a project, then add a file.", newProject: true);
            return;
        }

        if (!string.IsNullOrWhiteSpace(selectId))
        {
            var match = projects.FirstOrDefault(p =>
                string.Equals(p.Id, selectId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                ProjectList.SelectedItem = match;
                return;
            }
        }

        ProjectList.SelectedIndex = 0;
    }

    private void ProjectList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ProjectList.SelectedItem is LibraryProject project)
        {
            var items = project.Items
                .Where(i => !i.IsCompanionCopy)
                .OrderByDescending(i => i.CreatedUtc)
                .ToList();
            var sources = new DerivedSources(_store, ProjectList.Items.OfType<LibraryProject>());
            foreach (var item in items)
            {
                item.SourceStatus = sources.StatusOf(item.Id);
            }

            ItemList.ItemsSource = items;
            ProjectTitleText.Text = project.Name;
            WorkspaceText.Text = string.IsNullOrWhiteSpace(project.WorkspaceRootPath)
                ? "No linked folder"
                : $"Linked to {project.WorkspaceRootPath}";
            WorkspaceText.Text += project.Sharing switch
            {
                ProjectSharing.ThisProjectOnly => "  ·  Private: only sessions that attach it",
                ProjectSharing.LocalModelsOnly => "  ·  Private: only models on this computer",
                _ => string.Empty,
            };
            foreach (var choice in SharingMenu.Items.OfType<System.Windows.Controls.MenuItem>())
            {
                choice.IsChecked = (string)choice.Tag == project.Sharing.ToString();
            }

            WorkspaceText.ToolTip = WorkspaceText.Text;
            if (items.Count == 0)
            {
                ShowEmpty("This project has no items yet", "Add a file to start. Research and red-team can use these items.", newProject: false);
            }
            else
            {
                EmptyProjectPanel.Visibility = Visibility.Collapsed;
                ItemList.Visibility = Visibility.Visible;
            }
        }
        else
        {
            ItemList.ItemsSource = null;
            WorkspaceText.Text = string.Empty;
        }
    }

    private void ShowEmpty(string title, string detail, bool newProject)
    {
        EmptyProjectText.Text = title;
        EmptyProjectPanel.Visibility = Visibility.Visible;
        ItemList.Visibility = Visibility.Collapsed;
        EmptyAddButton.Visibility = newProject ? Visibility.Collapsed : Visibility.Visible;
        EmptyNewButton.Visibility = newProject ? Visibility.Visible : Visibility.Collapsed;
        if (EmptyProjectPanel.Child is System.Windows.Controls.StackPanel panel &&
            panel.Children.Count > 1 &&
            panel.Children[1] is System.Windows.Controls.TextBlock text)
        {
            text.Text = detail;
        }
    }

    private void ProjectMore_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectMoreButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = ProjectMoreButton;
            menu.IsOpen = true;
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ShowItemDates = ActualWidth >= 900;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void ItemList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            RemoveItem_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            OpenSelectedItem();
            e.Handled = true;
        }
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        string? name = SaveToLibraryDialog.PromptText(this, "New project", "Project name:", "New project");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        string? folder = null;
        var ask = MessageBox.Show(
            this,
            "Link a working folder now? (recommended — e.g. a folder under Documents)",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask == MessageBoxResult.Yes)
        {
            folder = BrowseFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            if (folder is null)
            {
                return;
            }
        }

        var project = _store.CreateProject(name, workspaceRootPath: folder);
        ReloadProjects(project.Id);
    }

    private void RenameProject_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            return;
        }

        string? name = SaveToLibraryDialog.PromptText(this, "Rename project", "New name:", project.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _store.RenameProject(project.Id, name);
        ReloadProjects(project.Id);
    }

    private void LinkFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            MessageBox.Show(this, "Select a project first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string start = !string.IsNullOrWhiteSpace(project.WorkspaceRootPath) && Directory.Exists(project.WorkspaceRootPath)
            ? project.WorkspaceRootPath!
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        string? folder = BrowseFolder(start);
        if (folder is null)
        {
            return;
        }

        _store.SetProjectWorkspaceRoot(project.Id, folder);
        ReloadProjects(project.Id);
        MessageBox.Show(
            this,
            $"Linked \"{project.Name}\" to:\n{folder}\n\nagent.json will sync into that folder for other agents.",
            "Folio",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            return;
        }

        string? path = project.WorkspaceRootPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            path = _store.GetProjectDirectory(project.Id);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Sharing_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project ||
            sender is not System.Windows.Controls.MenuItem { Tag: string tag } ||
            !Enum.TryParse(tag, out ProjectSharing sharing))
        {
            return;
        }

        _store.SetProjectSharing(project.Id, sharing);
        ReloadProjects(project.Id);
    }

    private void DeleteProject_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            return;
        }

        int itemCount = project.Items.Count(i => !i.IsCompanionCopy);
        var confirm = MessageBox.Show(
            this,
            $"Delete project \"{project.Name}\" and its {itemCount} item(s)?\n\n" +
            "It moves to the trash. You can restore it from Memory > Trash until you empty the trash. " +
            "Files in a linked folder stay where they are.",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _store.DeleteProject(project.Id);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                this,
                "The project was not deleted, because one of its files is in use.\n\n" + ex.Message,
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        ReloadProjects();
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            MessageBox.Show(this, "Select a project first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Add file to library project",
            Filter =
                "Documents|*.md;*.markdown;*.docx;*.pdf|" +
                "Markdown|*.md;*.markdown|Word|*.docx|PDF|*.pdf|All files|*.*",
            Multiselect = true,
        };

        if (!string.IsNullOrWhiteSpace(project.WorkspaceRootPath) && Directory.Exists(project.WorkspaceRootPath))
        {
            dialog.InitialDirectory = project.WorkspaceRootPath;
        }

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        int added = 0;
        int reused = 0;
        var errors = new List<string>();

        foreach (string path in dialog.FileNames)
        {
            try
            {
                var result = await ImportProgressWindow.RunAsync(
                    this,
                    $"Adding {Path.GetFileName(path)}",
                    (progress, ct) => DocumentIngestService.IngestAsync(path, progress, ct));
                if (!result.Success || string.IsNullOrWhiteSpace(result.Markdown))
                {
                    errors.Add($"{Path.GetFileName(path)}: {result.ErrorMessage ?? "ingest failed"}");
                    continue;
                }

                string title = Path.GetFileNameWithoutExtension(path);
                var stored = _store.AddMarkdownItemDetailed(
                    project.Id,
                    title,
                    result.Markdown!,
                    LibraryItemKind.Source,
                    sourceHint: path,
                    createdBy: LibraryCreatedBy.Ingest,
                    assets: result.Assets);
                if (stored.Reused)
                {
                    reused++;
                }
                else
                {
                    added++;
                }
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{Path.GetFileName(path)}: cancelled");
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        ReloadProjects(project.Id);
        if (errors.Count > 0)
        {
            MessageBox.Show(
                this,
                $"Added {added} file(s)." +
                (reused > 0 ? $" Reused {reused} existing item(s)." : string.Empty) +
                "\n\n" + string.Join("\n", errors.Take(8)),
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        else if (reused > 0)
        {
            MessageBox.Show(
                this,
                added > 0
                    ? $"Added {added} file(s). {reused} already in the library, so Folio linked or reused the stored copy."
                    : $"{reused} file(s) already in the library. Folio linked or reused the stored copy.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void OpenItem_Click(object sender, RoutedEventArgs e) => OpenSelectedItem();

    private void ItemList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The selected row holds its own buttons; a quick double click on one must not also open the item.
        for (var part = e.OriginalSource as DependencyObject;
             part is System.Windows.Media.Visual && part is not System.Windows.Controls.ListBoxItem;
             part = System.Windows.Media.VisualTreeHelper.GetParent(part))
        {
            if (part is System.Windows.Controls.Primitives.ButtonBase)
            {
                return;
            }
        }

        OpenSelectedItem();
    }

    private void OpenSelectedItem()
    {
        if (ProjectList.SelectedItem is not LibraryProject project ||
            ItemList.SelectedItem is not LibraryItem item)
        {
            return;
        }

        try
        {
            string markdown = _store.ReadItemMarkdown(project.Id, item.Id);
            if (OpenLibraryItem is not null)
            {
                OpenLibraryItem(markdown, item.Title, new LibraryItemRef(project.Id, item.Id));
            }
            else
            {
                _openMarkdown(markdown, item.Title);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project ||
            ItemList.SelectedItem is not LibraryItem item)
        {
            return;
        }

        if (MessageBox.Show(
                this,
                $"Delete \"{item.Title}\" from the library and move it to trash?",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        var linking = _store.FindProjectsLinkingTo(project.Id, item.Id);
        bool everywhere = true;
        if (linking.Count > 0)
        {
            string names = string.Join(", ", linking.Select(p => p.Name));
            var choice = MessageBox.Show(
                this,
                $"Other projects link to this item: {names}.\nYes = remove everywhere. No = remove here only.",
                "Folio",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel)
            {
                return;
            }

            everywhere = choice == MessageBoxResult.Yes;
        }

        _store.RemoveItem(project.Id, item.Id, everywhere);
        ReloadProjects(project.Id);
    }

    private void Discuss_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not LibraryProject project ||
            ItemList.SelectedItem is not LibraryItem item)
        {
            MessageBox.Show(this, "Select a project item first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_discussMarkdown is null)
        {
            MessageBox.Show(this, "Discussion is not available from this window.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            string markdown = _store.ReadItemMarkdown(project.Id, item.Id);
            _discussMarkdown(markdown, item.Title, project.Id, item.Id);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Opens Blog post with this input.</summary>
    public Action<ArticleInput, Window, LibraryItemRef?>? WriteArticle { get; init; }

    private (LibraryProject Project, LibraryItem Item)? SelectedItem() =>
        ProjectList.SelectedItem is LibraryProject project && ItemList.SelectedItem is LibraryItem item
            ? (project, item)
            : null;

    private void WriteArticle_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem() is not var (project, item) || WriteArticle is null)
        {
            return;
        }

        RunOnItem(() =>
        {
            string markdown = _store.ReadItemMarkdown(project.Id, item.Id);
            WriteArticle(ArticleInput.FromDocument(item.Title, markdown, item.Id), this, new LibraryItemRef(project.Id, item.Id));
            ReloadProjects(project.Id);
        });
    }

    private void Publish_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem() is not var (project, item))
        {
            return;
        }

        RunOnItem(() =>
        {
            var dialog = new PublishArticleDialog(
                new ArticleStore(_store),
                new LibraryItemRef(project.Id, item.Id),
                item.Title,
                _store.ReadItemMarkdown(project.Id, item.Id),
                item.Publication)
            {
                Owner = this,
            };
            if (dialog.ShowDialog() == true)
            {
                ReloadProjects(dialog.Published!.ProjectId);
            }
        });
    }

    private void BackToDraft_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem() is not var (project, item))
        {
            return;
        }

        if (item.Publication is null)
        {
            MessageBox.Show(this, "This item is not marked as published.", "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RunOnItem(() => ReloadProjects(
            new ArticleStore(_store).BackToDraft(new LibraryItemRef(project.Id, item.Id)).ProjectId));
    }

    private void OpenPublished_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem() is not var (_, item))
        {
            return;
        }

        if (!ExternalLinks.TryOpen(item.Publication?.Url))
        {
            MessageBox.Show(this, "No web address is recorded for this item.", "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void RunOnItem(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            CrashLog.Write("LibraryWindow", ex);
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ContinueResearch_Click(object sender, RoutedEventArgs e) =>
        StartSession("continue-research");

    private void RedTeam_Click(object sender, RoutedEventArgs e) =>
        StartSession("red-team");

    private void StartSession(string mode)
    {
        if (ProjectList.SelectedItem is not LibraryProject project)
        {
            MessageBox.Show(this, "Select a project first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var settings = AppSettings.Load();
            if (!settings.CanRedTeam())
            {
                MessageBox.Show(
                    this,
                    "Make two different model slots ready under Edit → Settings…",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            int maxDoc = Math.Min(settings.ClampMaxInputCharacters(), ProjectSessionStarter.DefaultMaxDocumentChars);
            var seed = ProjectSessionStarter.Build(_store, project.Id, mode, maxDoc);

            if (string.Equals(mode, "red-team", StringComparison.OrdinalIgnoreCase))
            {
                var dialog = new RedTeamWindow(
                    seed.DocumentTitle,
                    seed.DocumentMarkdown,
                    notes => _openMarkdown(notes, $"{project.Name} red-team"))
                {
                    Owner = this,
                };
                dialog.PrefillLibraryAttach(seed.ProjectId, seed.FocusItemIds);
                dialog.PrefillDerivedFrom(seed.DerivedFromItemIds);
                dialog.ShowDialog();
            }
            else
            {
                var load = ResearchDossierStore.LoadForContinue(_store, project.Id);
                var dialog = new ResearchWindow(
                    load.DocumentTitle,
                    load.DocumentMarkdown,
                    notes => _openMarkdown(notes, $"{project.Name} research"))
                {
                    Owner = this,
                    WriteArticle = WriteArticle is null ? null : (input, owner) => WriteArticle(input, owner, null),
                };
                dialog.PrefillContinue(load);
                dialog.ShowDialog();
            }

            ReloadProjects(project.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Memory_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemoryWindow((markdown, title) => _openMarkdown(markdown, title))
        {
            OpenLibraryItem = OpenLibraryItem,
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void Guidance_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new GuidanceWindow { Owner = this };
        dialog.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string? BrowseFolder(string initialDirectory)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose project working folder",
            InitialDirectory = initialDirectory,
        };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
