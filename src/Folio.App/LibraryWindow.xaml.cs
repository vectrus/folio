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

        HeadingText.ToolTip = $"Library folder: {_store.Root}";
        RootText.ToolTip = HeadingText.ToolTip;
        _store.SyncFolders();
        ReloadProjects();
        WatchFolder();
    }

    private LibraryProject? SelectedProject => (ProjectTree.SelectedItem as LibraryFolderNode)?.Project;

    private void ReloadProjects(string? selectId = null)
    {
        selectId ??= SelectedProject?.Id;
        string? selectedItem = (ItemList.SelectedItem as LibraryItem)?.FileLabel;
        var closed = Nodes(ProjectTree.Items.OfType<LibraryFolderNode>())
            .Where(n => !n.IsExpanded)
            .Select(n => n.Folder)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var projects = _store.ListProjects();
        var root = LibraryFolderNode.Build(_store, projects);
        var nodes = Nodes([root]).ToList();
        foreach (var node in nodes)
        {
            node.IsExpanded = !closed.Contains(node.Folder);
        }

        var selected = nodes.FirstOrDefault(n =>
                selectId is not null && string.Equals(n.Project?.Id, selectId, StringComparison.OrdinalIgnoreCase))
            ?? nodes.FirstOrDefault(n => n.DocumentCount > 0)
            ?? root;
        for (var parent = selected.Parent; parent is not null; parent = parent.Parent)
        {
            parent.IsExpanded = true;
        }

        selected.IsSelected = true;
        ProjectTree.ItemsSource = new[] { root };
        RootText.Text = _store.Root;
        ShowFolder(selected, selectedItem);
    }

    private static IEnumerable<LibraryFolderNode> Nodes(IEnumerable<LibraryFolderNode> nodes) =>
        nodes.SelectMany(n => Nodes(n.Children).Prepend(n));

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is LibraryFolderNode node)
        {
            ShowFolder(node, null);
        }
    }

    private void ShowFolder(LibraryFolderNode node, string? selectFile)
    {
        ProjectTitleText.Text = node.Name;
        if (node.Project is not { } project)
        {
            ItemList.ItemsSource = null;
            WorkspaceText.Text = node.Folder;
            ShowEmpty("No documents in the library folder itself", "Add a file, or choose a folder on the left.", newProject: false);
            return;
        }

        var items = project.Items.Where(i => !i.IsCompanionCopy).ToList();
        var sources = new DerivedSources(_store, _store.ListProjects());
        foreach (var item in items)
        {
            item.SourceStatus = sources.StatusOf(item.Id);
        }

        foreach (string path in _store.ListUnreadFiles(project))
        {
            items.Add(new LibraryItem
            {
                Id = "unread:" + path,
                Title = Path.GetFileNameWithoutExtension(path),
                FileName = Path.GetFileName(path),
                SourceHint = path,
                Kind = LibraryStore.IsImportableFile(path) ? LibraryItemKind.Source : LibraryItemKind.Other,
                CreatedUtc = File.GetLastWriteTimeUtc(path),
                IsUnread = true,
            });
        }

        items = items.OrderBy(i => i.FileLabel, StringComparer.CurrentCultureIgnoreCase).ToList();
        ItemList.ItemsSource = items;
        if (selectFile is not null)
        {
            ItemList.SelectedItem = items.FirstOrDefault(i => string.Equals(i.FileLabel, selectFile, StringComparison.OrdinalIgnoreCase));
        }

        WorkspaceText.Text = project.WorkspaceRootPath + project.Sharing switch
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
            ShowEmpty("No documents in this folder", "Add a file here, or put one in the folder with Explorer.", newProject: false);
        }
        else
        {
            EmptyProjectPanel.Visibility = Visibility.Collapsed;
            ItemList.Visibility = Visibility.Visible;
        }
    }

    // ---- Changes made outside Folio ----

    private FileSystemWatcher? _watcher;
    private readonly System.Windows.Threading.DispatcherTimer _diskTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private void WatchFolder()
    {
        _diskTimer.Tick += async (_, _) =>
        {
            _diskTimer.Stop();
            try
            {
                await Task.Run(() => _store.SyncFolders());
                if (_watcher is not null)
                {
                    ReloadProjects();
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("LibraryWindow.SyncFolders", ex);
            }
        };
        Closed += (_, _) =>
        {
            _diskTimer.Stop();
            _watcher?.Dispose();
            _watcher = null;
        };
        try
        {
            _watcher = new FileSystemWatcher(_store.Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _watcher.Created += (_, e) => OnDiskChange(e.FullPath);
            _watcher.Deleted += (_, e) => OnDiskChange(e.FullPath);
            _watcher.Changed += (_, e) => OnDiskChange(e.FullPath);
            _watcher.Renamed += (_, e) => OnDiskChange(e.FullPath);
            _watcher.Error += (_, _) => OnDiskChange(null);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Some network folders cannot be watched. The folder is still read when the window opens.
            CrashLog.Write("LibraryWindow.WatchFolder", ex);
        }
    }

    private void OnDiskChange(string? path)
    {
        if (path is not null && _store.IsOwnFile(path))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_watcher is not null)
            {
                _diskTimer.Stop();
                _diskTimer.Start();
            }
        });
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
        string parent = (ProjectTree.SelectedItem as LibraryFolderNode)?.Folder ?? _store.Root;
        string? name = SaveToLibraryDialog.PromptText(
            this, "New folder", $"New folder in \"{Path.GetFileName(Path.TrimEndingDirectorySeparator(parent))}\":", "New project");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        RunOnItem(() => ReloadProjects(_store.CreateProjectIn(parent, name).Id));
    }

    private void RenameProject_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is not { } project)
        {
            return;
        }

        string? name = SaveToLibraryDialog.PromptText(this, "Rename folder", "New name:", project.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        RunOnItem(() =>
        {
            _store.RenameProject(project.Id, name);
            ReloadProjects(project.Id);
        });
    }

    private void RenameItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is not { } project || ItemList.SelectedItem is not LibraryItem item)
        {
            return;
        }

        string? name = SaveToLibraryDialog.PromptText(this, "Rename document", "New name:", Path.GetFileNameWithoutExtension(item.FileLabel));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        RunOnItem(() =>
        {
            if (item.IsUnread)
            {
                _store.RenameUnreadFile(item.SourceHint!, name);
            }
            else
            {
                _store.RenameItem(project.Id, item.Id, name);
            }

            ReloadProjects(project.Id);
        });
    }

    private void MoveMenu_Opened(object sender, RoutedEventArgs e)
    {
        MoveMenu.Items.Clear();
        if (SelectedProject is not { } project || ItemList.SelectedItem is not LibraryItem item)
        {
            return;
        }

        foreach (var target in _store.ListProjects().Where(p => p.Id != project.Id))
        {
            var choice = new System.Windows.Controls.MenuItem { Header = new System.Windows.Controls.TextBlock { Text = target.DisplayLabel } };
            choice.Click += (_, _) => RunOnItem(() =>
            {
                if (item.IsUnread)
                {
                    _store.MoveUnreadFile(item.SourceHint!, target.Id);
                }
                else
                {
                    _store.MoveItem(project.Id, item.Id, target.Id);
                }

                ReloadProjects(project.Id);
            });
            MoveMenu.Items.Add(choice);
        }
    }

    private void ItemMenu_Opened(object sender, RoutedEventArgs e)
    {
        MoveMenu_Opened(sender, e);
        // Moving a linked document would move the text it is linked to.
        MoveMenu.IsEnabled = MoveMenu.Items.Count > 0 && ItemList.SelectedItem is LibraryItem { IsLink: false };
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProject is not { } project)
        {
            return;
        }

        string path = project.WorkspaceRootPath!;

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
        if (SelectedProject is not { } project ||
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
        if (SelectedProject is not { } project)
        {
            return;
        }

        int itemCount = _store.ProjectsInFolderOf(project.Id)
            .Sum(p => p.Items.Count(i => !i.IsCompanionCopy) + _store.ListUnreadFiles(p).Count);
        var confirm = MessageBox.Show(
            this,
            $"Delete the folder \"{project.Name}\" with everything in it ({itemCount} document(s))?\n\n" +
            "It moves to the trash. You can restore it from Memory > Trash until you empty the trash.",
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
        if (SelectedProject is not { } project)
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

                var stored = _store.AddDocument(project.Id, path, result.Markdown!, result.Assets);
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

    /// <summary>
    /// The selected document with its text. A PDF or Word file that was put in the folder is read first.
    /// Null when there is nothing to read.
    /// </summary>
    private async Task<(LibraryProject Project, LibraryItem Item)?> ReadSelectedAsync()
    {
        if (SelectedItem() is not { } selected)
        {
            return null;
        }

        var (project, item) = selected;
        if (!item.IsUnread)
        {
            return selected;
        }

        string path = item.SourceHint!;
        if (!LibraryStore.IsImportableFile(path))
        {
            if (!ExternalLinks.TryOpenFile(path))
            {
                MessageBox.Show(this, $"Folio cannot read {item.FileLabel}. Use Open folder to open it with another program.", "Folio",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }

            return null;
        }

        try
        {
            var result = await ImportProgressWindow.RunAsync(
                this,
                $"Reading {item.FileLabel}",
                (progress, ct) => DocumentIngestService.IngestAsync(path, progress, ct));
            if (!result.Success || string.IsNullOrWhiteSpace(result.Markdown))
            {
                MessageBox.Show(this, result.ErrorMessage ?? "No text was found in this document.", "Folio",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            var stored = _store.AddDocument(project.Id, path, result.Markdown, result.Assets);
            ReloadProjects(project.Id);
            return (project, stored.Item);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            CrashLog.Write("LibraryWindow.ReadSelected", ex);
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
    }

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

    private async void OpenSelectedItem()
    {
        if (await ReadSelectedAsync() is not var (project, item))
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
        if (SelectedProject is not { } project ||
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
        if (SelectedProject is not { } project ||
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
        SelectedProject is { } project && ItemList.SelectedItem is LibraryItem item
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
        if (SelectedProject is not { } project)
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

}
