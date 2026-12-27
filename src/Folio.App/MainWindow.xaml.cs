using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Folio.App.Ai;
using Folio.App.Help;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Theme;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private readonly Dictionary<TabItem, MarkdownTabView> _views = new();
    private DiscussWindow? _discussWindow;
    private bool _sidebarNarrow;
    private bool _sidebarChosenByUser;

    public int TabCount => Tabs.Items.Count;

    public MainWindow()
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        Loaded += (_, _) => ApplySidebarWidth(ActualWidth > 0 ? ActualWidth : Width);
        ApplySidebarWidth(Width);
    }

    public void ShowEmptyState()
    {
        Tabs.Visibility = Visibility.Collapsed;
        DocumentChrome.Visibility = Visibility.Collapsed;
        EmptyStatePanel.Visibility = Visibility.Visible;
        Title = "Folio";
    }

    /// <summary>Offers texts that an earlier run could not save, for example after a crash.</summary>
    public void OfferRecovery()
    {
        RecoveryStore.RemoveOldDismissed();
        var entries = RecoveryStore.List();
        if (entries.Count == 0)
        {
            return;
        }

        string names = string.Join("\n", entries.Take(8).Select(e => $"• {e.Title} ({e.Utc.ToLocalTime():d MMM HH:mm})"));
        if (entries.Count > 8)
        {
            names += $"\n• and {entries.Count - 8} more";
        }

        var answer = MessageBox.Show(
            this,
            "Folio stopped before these texts were saved:\n\n" + names +
            "\n\nOpen them now? They open as new tabs, and the original files stay as they are.",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);
        if (answer == MessageBoxResult.Yes)
        {
            foreach (RecoveryEntry entry in entries)
            {
                OpenUntitledWithText(entry.Markdown, entry.TabTitle);
                if (GetSelectedView() is { } recovered)
                {
                    recovered.SuggestedSavePath = entry.Path;
                    recovered.LibraryTarget = entry.LibraryItem;
                }

                RecoveryStore.Forget(entry.Id);
            }
        }
        else
        {
            RecoveryStore.Dismiss(entries);
        }
    }

    private void ShowTabs()
    {
        EmptyStatePanel.Visibility = Visibility.Collapsed;
        DocumentChrome.Visibility = Visibility.Visible;
        Tabs.Visibility = Visibility.Visible;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_sidebarChosenByUser)
        {
            ApplySidebarWidth(e.NewSize.Width);
        }
    }

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        _sidebarChosenByUser = true;
        _sidebarNarrow = !_sidebarNarrow;
        ApplySidebarWidth(ActualWidth);
    }

    private void GapMapMore_Click(object sender, RoutedEventArgs e)
    {
        if (GapMapMoreButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = GapMapMoreButton;
            menu.IsOpen = true;
        }
    }

    private void ApplySidebarWidth(double windowWidth)
    {
        if (!_sidebarChosenByUser)
        {
            _sidebarNarrow = windowWidth < 1000;
        }

        SidebarColumn.Width = new GridLength(_sidebarNarrow ? 56 : 216);
        Visibility labels = _sidebarNarrow ? Visibility.Collapsed : Visibility.Visible;
        WriteHeading.Visibility = labels;
        InvestigateHeading.Visibility = labels;
        KnowledgeHeading.Visibility = labels;
        SettingsLabel.Visibility = labels;
        HideSidebarLabels(this, labels);
    }

    private static void HideSidebarLabels(DependencyObject root, Visibility visibility)
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock block && Equals(block.Tag, "SidebarLabel"))
            {
                block.Visibility = visibility;
            }

            HideSidebarLabels(child, visibility);
        }
    }

    public void OpenNewUntitledTab()
    {
        AttachTab(new MarkdownTabView(null));
    }

    /// <summary>Opens a library item, or shows its tab when it is already open.</summary>
    private void OpenLibraryItem(string markdown, string title, LibraryItemRef target)
    {
        foreach (var pair in _views)
        {
            if (string.Equals(pair.Value.LibraryTarget?.ItemId, target.ItemId, StringComparison.OrdinalIgnoreCase))
            {
                Tabs.SelectedItem = pair.Key;
                pair.Value.LibraryTarget = target;
                if (!pair.Value.IsDirty && pair.Value.MarkdownText != markdown)
                {
                    pair.Value.LoadText(markdown, markDirty: false, displayNameOverride: title);
                }

                return;
            }
        }

        var view = new MarkdownTabView(null) { LibraryTarget = target };
        AttachTab(view);
        view.LoadText(markdown, markDirty: false, displayNameOverride: title);
    }

    public void OpenUntitledWithText(
        string markdown,
        string? displayNameOverride = null,
        Folio.App.Ingest.ImportedAssets? assets = null)
    {
        var view = new MarkdownTabView(null);
        view.SetImportedAssets(assets);
        AttachTab(view);
        view.LoadText(markdown, markDirty: true, displayNameOverride: displayNameOverride);
    }

    private void OpenResearchNotes(string markdown, OpenedNotes notes)
    {
        OpenUntitledWithText(markdown);
        GetSelectedView()?.SetResearchOrigin(notes);
    }

    public IReadOnlyList<string> GetOpenSavedFilePaths()
    {
        return _views.Values
            .Where(v => !v.IsUntitled && !string.IsNullOrWhiteSpace(v.FilePath))
            .Select(v => v.FilePath!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Open tabs with text for Combine — saved files by path, imported/untitled
    /// tabs by their current editor Markdown (so PDF/DOCX imports are included).
    /// </summary>
    public IReadOnlyList<CombineSource> GetOpenTabsForCombine()
    {
        var sources = new List<CombineSource>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MarkdownTabView view in _views.Values)
        {
            string markdown = view.MarkdownText;
            if (string.IsNullOrWhiteSpace(markdown))
            {
                continue;
            }

            CombineSource source;
            if (!view.IsUntitled && !string.IsNullOrWhiteSpace(view.FilePath))
            {
                source = CombineSource.FromPath(view.FilePath!);
            }
            else
            {
                string title = view.DisplayName;
                if (title.EndsWith(" (imported)", StringComparison.OrdinalIgnoreCase))
                {
                    title = title[..^" (imported)".Length].TrimEnd();
                }

                string titleForHeading = Path.GetFileNameWithoutExtension(title);
                if (string.IsNullOrWhiteSpace(titleForHeading))
                {
                    titleForHeading = title;
                }

                source = CombineSource.FromMarkdown(
                    titleForHeading,
                    markdown,
                    displayKey: $"opentab:{view.GetHashCode():X8}:{view.DisplayName}");
            }

            if (seenKeys.Add(source.DisplayKey))
            {
                sources.Add(source);
            }
        }

        return sources;
    }

    /// <summary>
    /// Opens the given path in a new tab, or focuses the existing tab if the
    /// same file is already open. PDF/DOCX are imported as untitled Markdown tabs.
    /// </summary>
    public void OpenFileInNewTab(string path)
    {
        if (DocumentIngestService.IsImportableExtension(path))
        {
            _ = ImportDocumentAsync(path);
            return;
        }

        string normalized = TryNormalize(path);

        foreach (var pair in _views)
        {
            if (pair.Value.FilePath is not null &&
                string.Equals(TryNormalize(pair.Value.FilePath), normalized, StringComparison.OrdinalIgnoreCase))
            {
                Tabs.SelectedItem = pair.Key;
                return;
            }
        }

        AttachTab(new MarkdownTabView(path));
    }

    private async Task ImportDocumentAsync(string path)
    {
        DocumentIngestResult result;
        try
        {
            result = await ImportProgressWindow.RunAsync(
                this,
                $"Importing {Path.GetFileName(path)}",
                (progress, ct) => DocumentIngestService.IngestAsync(path, progress, ct));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Import failed:\n{ex.Message}",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!result.Success)
        {
            string message = result.ErrorMessage ?? "This document cannot be imported.";
            if (message.Contains("OCR", StringComparison.Ordinal))
            {
                OfferSetupCheck(message);
                return;
            }

            MessageBox.Show(
                this,
                message,
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        string displayName = string.IsNullOrWhiteSpace(result.SourceFileName)
            ? "Imported"
            : $"{result.SourceFileName} (imported)";

        OpenUntitledWithText(result.Markdown!, displayName, result.Assets);
    }

    private void AttachTab(MarkdownTabView view)
    {
        var tabItem = new TabItem { Content = view };
        tabItem.Header = BuildHeader(view, tabItem);

        view.TitleChanged += (_, _) => UpdateHeaderText(tabItem, view.TitleForUi);
        view.OpenMarkdownPathRequested += (_, requestedPath) => OpenFileInNewTab(requestedPath);
        view.SelectionAssistRequested += (_, action) => OpenSelectionAssist(view, action);
        view.ScienceCheckRequested += (_, _) => OpenScienceCheck(view);

        _views[tabItem] = view;
        Tabs.Items.Add(tabItem);
        ShowTabs();
        Tabs.SelectedItem = tabItem;
        UpdateWindowTitle(view);
    }

    private static string TryNormalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private object BuildHeader(MarkdownTabView view, TabItem tabItem)
    {
        var panel = new DockPanel { LastChildFill = true };

        var closeButton = new Button
        {
            Content = "✕",
            Padding = new Thickness(4, 0, 0, 0),
            Margin = new Thickness(8, 0, 0, 0),
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = "Close tab",
        };
        closeButton.Click += (_, _) => TryCloseTab(tabItem);
        DockPanel.SetDock(closeButton, Dock.Right);

        var text = new TextBlock
        {
            Text = view.TitleForUi,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 180,
            ToolTip = view.FilePath ?? "Untitled",
        };

        panel.Children.Add(closeButton);
        panel.Children.Add(text);

        return panel;
    }

    private void UpdateHeaderText(TabItem tabItem, string title)
    {
        if (tabItem.Header is DockPanel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is TextBlock tb)
                {
                    tb.Text = title;
                    if (_views.TryGetValue(tabItem, out var view))
                    {
                        tb.ToolTip = view.FilePath ?? "Untitled";
                    }
                }
            }
        }

        if (Tabs.SelectedItem == tabItem && _views.TryGetValue(tabItem, out var selected))
        {
            UpdateWindowTitle(selected);
        }
    }

    private void UpdateWindowTitle(MarkdownTabView view)
    {
        Title = $"{view.TitleForUi} - Folio";
    }

    private MarkdownTabView? GetSelectedView()
    {
        if (Tabs.SelectedItem is TabItem item && _views.TryGetValue(item, out var view))
        {
            return view;
        }

        return null;
    }

    private bool TryCloseTab(TabItem tabItem)
    {
        if (_views.TryGetValue(tabItem, out var view))
        {
            if (!view.ConfirmDiscardOrSave())
            {
                return false;
            }

            view.Cleanup();
            _views.Remove(tabItem);
        }

        Tabs.Items.Remove(tabItem);

        if (Tabs.Items.Count == 0)
        {
            ShowEmptyState();
        }

        return true;
    }

    private void CloseCurrentTab()
    {
        if (Tabs.SelectedItem is TabItem item)
        {
            TryCloseTab(item);
        }
    }

    private void NewMenuItem_Click(object sender, RoutedEventArgs e)
    {
        OpenNewUntitledTab();
    }

    private void OpenMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a document...",
            Filter =
                "Supported documents (*.md;*.markdown;*.docx;*.pdf)|*.md;*.markdown;*.docx;*.pdf|" +
                "Markdown files (*.md;*.markdown)|*.md;*.markdown|" +
                "Word documents (*.docx)|*.docx|" +
                "PDF files (*.pdf)|*.pdf|" +
                "All files (*.*)|*.*",
        };

        if (dialog.ShowDialog(this) == true)
        {
            OpenFileInNewTab(dialog.FileName);
        }
    }

    private void ImportMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import a Word or PDF document...",
            Filter =
                "Word & PDF (*.docx;*.pdf)|*.docx;*.pdf|" +
                "Word documents (*.docx)|*.docx|" +
                "PDF files (*.pdf)|*.pdf|" +
                "All files (*.*)|*.*",
        };

        if (dialog.ShowDialog(this) == true)
        {
            OpenFileInNewTab(dialog.FileName);
        }
    }

    private void ImportUrlMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ImportUrlDialog
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true &&
            !string.IsNullOrWhiteSpace(dialog.ResultMarkdown))
        {
            OpenUntitledWithText(dialog.ResultMarkdown!, dialog.ResultDisplayName);
        }
    }

    private void SaveMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            return;
        }

        if (view.IsUntitled && view.LibraryTarget is null)
        {
            SaveUntitledWithLibraryOption(view);
            return;
        }

        view.Save();
    }

    private void SaveAsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            return;
        }

        // Always offer project/library registration for Save As.
        SaveUntitledWithLibraryOption(view);
    }

    private void SaveUntitledWithLibraryOption(MarkdownTabView view)
    {
        string suggested = view.IsUntitled
            ? (string.IsNullOrWhiteSpace(view.DisplayNameOverride) ? "Untitled.md" : view.DisplayNameOverride + ".md")
            : (view.FilePath is not null ? Path.GetFileName(view.FilePath) : "Untitled.md");

        var dialog = new SaveWithLibraryDialog(suggested, view.MarkdownText, LibraryItemKind.Source, assets: view.PendingAssets)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.SavedFilePath))
        {
            return;
        }

        view.BindSavedPath(dialog.SavedFilePath!, dialog.SavedMarkdown);

        if (dialog.SavedLibraryItem is not null)
        {
            view.KeepResearchOrigin(dialog.SavedLibraryItem.Id);
            MessageBox.Show(
                this,
                $"Saved and added to library project \"{dialog.SavedProjectName}\".",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void CombineMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CombineDialog(GetOpenTabsForCombine())
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrEmpty(dialog.ResultMarkdown))
        {
            OpenUntitledWithText(dialog.ResultMarkdown);
        }
    }

    private void LibraryMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new LibraryWindow(
            (markdown, title) => OpenUntitledWithText(markdown, title),
            (markdown, title, projectId, itemId) => OpenDiscussFromLibrary(markdown, title, projectId, itemId))
        {
            WriteArticle = OpenBlogFrom,
            OpenLibraryItem = OpenLibraryItem,
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void MemoryMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MemoryWindow((markdown, title) => OpenUntitledWithText(markdown, title))
        {
            OpenLibraryItem = OpenLibraryItem,
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void GuidanceMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new GuidanceWindow { Owner = this };
        dialog.ShowDialog();
    }

    private void AddToProjectMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveToLibraryDialog(
            view.DisplayName,
            view.MarkdownText,
            view.SummaryOf is null ? LibraryItemKind.Source : LibraryItemKind.Summarize,
            derivedFromItemIds: view.SummaryOf?.Source is { } source ? [source.ItemId] : null,
            createdBy: view.SummaryOf is null ? null : LibraryCreatedBy.Summarize)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            view.KeepResearchOrigin(dialog.SavedItem?.Id);
            MessageBox.Show(
                this,
                $"Saved to library project \"{dialog.SavedProjectName}\".",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void RedTeamMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new RedTeamWindow(
            view.DisplayName,
            view.MarkdownText,
            notesMarkdown => OpenUntitledWithText(notesMarkdown))
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void ResearchMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        OpenResearchMode(view, ResearchMode.Research);
    }

    private void ContinueResearchMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ContinueResearchDialog { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedLoad is null)
        {
            return;
        }

        var load = picker.SelectedLoad;
        var dialog = new ResearchWindow(
            load.DocumentTitle,
            load.DocumentMarkdown,
            notesMarkdown => OpenUntitledWithText(notesMarkdown))
        {
            Owner = this,
            WriteArticle = (input, owner) => OpenBlogFrom(input, owner, null),
            OpenNotesTab = OpenResearchNotes,
        };
        dialog.PrefillContinue(load);
        dialog.ShowDialog();
    }

    private void GapMapMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.GapMap);

    private void PriorArtMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.PriorArt);

    private void ContradictionMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.ContradictionHunt);

    private void TransferMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.Transfer);

    private void HypothesisMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.HypothesisSheet);

    private void SynthesisMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedResearchMode(ResearchMode.Synthesis);

    private void OpenSelectedResearchMode(ResearchMode mode)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        OpenResearchMode(view, mode);
    }

    private void OpenResearchMode(MarkdownTabView view, ResearchMode mode)
    {
        var dialog = new ResearchWindow(
            view.DisplayName,
            view.MarkdownText,
            notesMarkdown => OpenUntitledWithText(notesMarkdown),
            mode)
        {
            Owner = this,
            WriteArticle = (input, owner) => OpenBlogFrom(input, owner, view.LibraryTarget),
            OpenNotesTab = OpenResearchNotes,
            DocumentItem = view.LibraryTarget,
            EditorSelection = view.SelectedMarkdown,
        };

        if (mode == ResearchMode.Synthesis)
        {
            dialog.PrefillAttachedNotes(CollectOpenNoteTabs(view));
        }

        dialog.ShowDialog();
    }

    private string CollectOpenNoteTabs(MarkdownTabView current)
    {
        var sb = new System.Text.StringBuilder();
        foreach (MarkdownTabView other in _views.Values)
        {
            if (ReferenceEquals(other, current) || string.IsNullOrWhiteSpace(other.MarkdownText))
            {
                continue;
            }

            string name = other.DisplayName ?? string.Empty;
            if (!LooksLikeResearchNotes(name) && !LooksLikeResearchNotes(other.MarkdownText))
            {
                continue;
            }

            sb.AppendLine($"## Open tab: {name}");
            sb.AppendLine();
            string body = other.MarkdownText.Trim();
            if (body.Length > 8_000)
            {
                body = body[..8_000].TrimEnd() + "\n…(truncated)";
            }

            sb.AppendLine(body);
            sb.AppendLine();
        }

        return sb.ToString().Trim();
    }

    private static bool LooksLikeResearchNotes(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return text.Contains("Research notes", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Discussion notes", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Gap map", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Hypothesis", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Prior art", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Contradiction", StringComparison.OrdinalIgnoreCase)
               || text.Contains("transfer notes", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Red-team notes", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Blog draft", StringComparison.OrdinalIgnoreCase);
    }

    private void AiEditSelectionMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.Edit);

    private void AiResearchSelectionMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.Research);

    private void AiRedTeamSelectionMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.RedTeam);

    private void OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction action)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open a document and select some text first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        OpenSelectionAssist(view, action);
    }

    private void OpenSelectionAssist(MarkdownTabView view, Ai.SelectionAssistAction action)
    {
        if (!view.HasSelection)
        {
            MessageBox.Show(
                this,
                "Select some text in the editor first, then right-click it or use Edit → Edit selection with AI.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        RunSelectionAssist(view, action, view.SelectionStart, view.SelectionLength, localCheck: null);
    }

    private void RunSelectionAssist(
        MarkdownTabView view,
        Ai.SelectionAssistAction action,
        int start,
        int length,
        Science.ScienceCheckReport? localCheck)
    {
        // Capture the exact range now so the replacement lands on the same text.
        string markdown = view.MarkdownText;
        string original = markdown.Substring(start, length);

        SelectionAssistWindow dialog;
        try
        {
            dialog = new SelectionAssistWindow(view.DisplayName, markdown, start, length, action, localCheck)
            {
                Owner = this,
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (dialog.ShowDialog() != true || dialog.ResultText is null)
        {
            view.FocusEditor();
            return;
        }

        if (!view.ReplaceRange(start, length, original, dialog.ResultText))
        {
            MessageBox.Show(
                this,
                "The document changed while the assistant was open, so the draft was not applied. " +
                "Copy it from the dialog next time, or run the edit again.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ScienceCheckMenuItem_Click(object sender, RoutedEventArgs e) => OpenScienceCheckForCurrentTab();

    private void OpenScienceCheckForCurrentTab()
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open a document and select some text first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        OpenScienceCheck(view);
    }

    private void OpenScienceCheck(MarkdownTabView view)
    {
        if (!view.HasSelection)
        {
            MessageBox.Show(
                this,
                "Select some text in the editor first, then right-click it or use Edit → Check science.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        int start = view.SelectionStart;
        int length = view.SelectionLength;
        var dialog = new ScienceCheckWindow(BuildScienceCheckRequest(view)) { Owner = this };
        dialog.ShowDialog();
        if (dialog.ResearchRequested)
        {
            RunSelectionAssist(view, Ai.SelectionAssistAction.Research, start, length, dialog.Report);
            return;
        }

        view.FocusEditor();
    }

    /// <summary>The selection as it is now. The document changes only through the confirmed insert.</summary>
    internal ScienceCheckRequest BuildScienceCheckRequest(MarkdownTabView view)
    {
        int start = view.SelectionStart;
        int length = view.SelectionLength;
        string original = view.MarkdownText.Substring(start, length);
        return new ScienceCheckRequest(view.DisplayName, "Selection", original)
        {
            OpenNotes = markdown => OpenUntitledWithText(markdown, "Science check"),
            InsertAfterSelection = markdown => view.InsertBelowRange(start, length, original, markdown),
            CanResearchUnchecked = true,
        };
    }

    private void DiscussMenuItem_Click(object sender, RoutedEventArgs e)
    {
        OpenDiscuss(libraryPin: null, followCurrentTab: true);
    }

    private void QuickNoteMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        string? seed = null;
        if (view is not null && view.SelectionLength > 0)
        {
            string markdown = view.MarkdownText;
            int start = view.SelectionStart;
            int length = view.SelectionLength;
            if (start >= 0 && length > 0 && start + length <= markdown.Length)
            {
                seed = markdown.Substring(start, length);
            }
        }

        var dialog = new QuickNoteWindow(
            (markdown, title) => OpenUntitledWithText(markdown, title),
            seedBody: seed)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true && dialog.ArticleIdea is { } idea)
        {
            OpenBlogDraft(idea.Title, idea.Body, idea.Body, view: null);
        }
    }

    private void BlogMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        string title = view?.DisplayName ?? "Untitled";
        string markdown = view?.MarkdownText ?? string.Empty;
        OpenBlogDraft(title, markdown, initialBrief: null, view);
    }

    private void VoiceMenuItem_Click(object sender, RoutedEventArgs e) =>
        new VoiceWindow { Owner = this }.ShowDialog();

    /// <summary>Reads the selection, or the whole text when nothing is selected.</summary>
    private void ReadAloudMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        string text = view is null ? string.Empty : view.HasSelection ? view.SelectedMarkdown : view.MarkdownText;
        if (view is null || string.IsNullOrWhiteSpace(text))
        {
            MessageBox.Show(this, "Open a text first.", "Folio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        new ReadAloudWindow(view.DisplayName, text) { Owner = this }.ShowDialog();
    }

    private void OpenBlogDraft(string title, string markdown, string? initialBrief, MarkdownTabView? view) =>
        ShowBlog(
            new BlogWindow(title, markdown, OpenBlogNotes, initialBrief)
            {
                Owner = this,
                EditorSelection = view?.SelectedMarkdown ?? string.Empty,
                OpenDocuments = () => CaptureDiscussHost().OpenTabs,
                OpenLibraryItem = (article, name, target) =>
                {
                    // The tab still shows the text that Blog post started with. Saving it later would undo the
                    // edits, so it follows the saved article.
                    if (view is not null && view.LibraryTarget?.ItemId == target.ItemId && view.MarkdownText == markdown)
                    {
                        view.LoadText(article, markDirty: false, displayNameOverride: name);
                    }

                    OpenLibraryItem(article, name, target);
                },
            },
            string.IsNullOrWhiteSpace(markdown)
                ? null
                : ArticleInput.FromDocument(title, markdown, view?.LibraryTarget?.ItemId),
            view?.LibraryTarget,
            view);

    /// <summary>Blog post with research, a discussion, or a library item as input.</summary>
    private void OpenBlogFrom(ArticleInput input, Window owner, LibraryItemRef? documentItem) =>
        ShowBlog(
            new BlogWindow(input.Title, input.Markdown, OpenBlogNotes)
            {
                Owner = owner,
                OpenDocuments = () => CaptureDiscussHost().OpenTabs,
                OpenLibraryItem = OpenLibraryItem,
            },
            input,
            documentItem);

    private void OpenBlogNotes(string markdown) => OpenUntitledWithText(markdown, "Blog draft");

    private static void ShowBlog(
        BlogWindow window, ArticleInput? input, LibraryItemRef? documentItem, MarkdownTabView? tab = null)
    {
        if (input is not null)
        {
            window.Prefill(input, documentItem, tab?.FilePath, tab?.ResearchOriginId);
        }

        window.ShowDialog();
    }

    /// <summary>Puts the current tab in Article drafts. Null when there is nothing to save.</summary>
    private (LibraryItemRef Article, string Title)? SaveTabAsArticle(MarkdownTabView view)
    {
        var articles = ArticleStore.FromSettings();
        string title = ArticleStore.TitleOf(view.MarkdownText, view.DisplayName);
        if (view.LibraryTarget is { } target && LibraryItemSaver.Resolve(articles.Library, target) is { } current)
        {
            if (view.IsDirty && !view.Save())
            {
                return null;
            }

            return (current, title);
        }

        if (!view.IsUntitled && view.IsDirty && !view.Save())
        {
            return null;
        }

        LibraryItemRef article = articles.SaveDraft(title, view.MarkdownText, sourceFile: view.FilePath);
        if (view.IsUntitled)
        {
            view.BindLibraryItem(article, title);
        }

        return (article, title);
    }

    private void ArticleDraftMenuItem_Click(object sender, RoutedEventArgs e) => WithArticle(view =>
    {
        // Text from another item, such as research, stays there; the article is a copy with its own life.
        bool copy = view.LibraryTarget is not null;
        var articles = ArticleStore.FromSettings();
        string title = ArticleStore.TitleOf(view.MarkdownText, view.DisplayName);
        if (copy)
        {
            var item = LibraryItemSaver.Resolve(articles.Library, view.LibraryTarget!);
            var project = item is null ? null : articles.Library.GetProject(item.ProjectId);
            if (project?.Role is ArticleStore.DraftRole or ArticleStore.PublishedRole)
            {
                view.Save();
                Inform($"\"{title}\" is already in {project.Name}. Your changes are saved there.");
                return;
            }

            var saved = articles.Library.AddMarkdownItemDetailed(
                articles.EnsureDrafts().Id,
                title,
                view.MarkdownText,
                LibraryItemKind.Blog,
                derivedFromItemIds: [view.LibraryTarget!.ItemId],
                createdBy: LibraryCreatedBy.Blog,
                keepOwnCopy: true);
            OpenLibraryItem(view.MarkdownText, title, new LibraryItemRef(saved.ProjectId, saved.Item.Id));
        }
        else if (SaveTabAsArticle(view) is null)
        {
            return;
        }

        Inform($"Saved \"{title}\" in the library under {ArticleStore.DraftProjectName}.");
    });

    private void ImportPostsMenuItem_Click(object sender, RoutedEventArgs e) =>
        new ImportPostsDialog(ArticleStore.FromSettings()) { Owner = this }.ShowDialog();

    private void PublishMenuItem_Click(object sender, RoutedEventArgs e) => WithArticle(view =>
    {
        if (SaveTabAsArticle(view) is not var (article, title))
        {
            return;
        }

        var articles = ArticleStore.FromSettings();
        ArticlePublication? current = articles.Library.GetProject(article.ProjectId)?.Items
            .FirstOrDefault(i => i.Id == article.ItemId)?.Publication;
        var dialog = new PublishArticleDialog(articles, article, title, view.MarkdownText, current) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            if (view.LibraryTarget is not null)
            {
                view.LibraryTarget = dialog.Published;
            }

            Inform($"\"{title}\" is now in the library under {ArticleStore.PublishedProjectName}.");
        }
    });

    private void WithArticle(Action<MarkdownTabView> action)
    {
        var view = GetSelectedView();
        if (view is null || string.IsNullOrWhiteSpace(view.MarkdownText))
        {
            Inform("Open the article first.");
            return;
        }

        try
        {
            action(view);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Article", ex);
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Inform(string message) =>
        MessageBox.Show(this, message, "Folio", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OpenDiscussFromLibrary(string markdown, string title, string projectId, string itemId)
    {
        OpenDiscuss(
            new DiscussLibraryPin(projectId, itemId, title, markdown),
            followCurrentTab: false);
    }

    private void OpenDiscuss(DiscussLibraryPin? libraryPin, bool followCurrentTab)
    {
        if (_discussWindow is not null)
        {
            if (libraryPin is not null)
            {
                _discussWindow.PinLibraryItem(libraryPin);
            }
            else if (followCurrentTab)
            {
                _discussWindow.FocusCurrentTab();
            }

            _discussWindow.Activate();
            return;
        }

        _discussWindow = new DiscussWindow(
            CaptureDiscussHost,
            notesMarkdown => OpenUntitledWithText(notesMarkdown, "Discussion notes"),
            (markdown, title) => OpenUntitledWithText(markdown, title),
            InsertIntoCurrentTab,
            libraryPin)
        {
            Owner = this,
            OpenLibraryItem = OpenLibraryItem,
            WriteArticle = OpenBlogFrom,
        };
        _discussWindow.Closed += (_, _) => _discussWindow = null;
        _discussWindow.Show();
    }

    private DiscussHostState CaptureDiscussHost()
    {
        var tabs = new List<DiscussTabSnapshot>();
        DiscussTabSnapshot? current = null;
        MarkdownTabView? selected = GetSelectedView();

        foreach (MarkdownTabView view in _views.Values)
        {
            var snap = new DiscussTabSnapshot(
                view.GetHashCode().ToString("X8"),
                view.DisplayName,
                view.MarkdownText,
                view.SelectedMarkdown,
                view.LibraryTarget);
            tabs.Add(snap);
            if (ReferenceEquals(view, selected))
            {
                current = snap;
            }
        }

        return new DiscussHostState(current, tabs);
    }

    private void InsertIntoCurrentTab(string text)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open a document tab first, then insert the reply.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        view.InsertMarkdown(text);
    }

    private void SummarizeMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(view.MarkdownText))
        {
            MessageBox.Show(
                this,
                "This tab has no usable text to summarize. Import a document or URL first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var dialog = new SummarizeWindow(
            view.DisplayName,
            view.MarkdownText,
            notesMarkdown =>
            {
                var origin = SummaryOrigin.FindOrUnknown(view.LibraryTarget, view.FilePath, view.MarkdownText);
                OpenUntitledWithText(notesMarkdown, $"{view.DisplayName} summary");
                if (GetSelectedView() is { } summary)
                {
                    summary.SummaryOf = origin;
                }
            })
        {
            Owner = this,
            DocumentItem = view.LibraryTarget,
            DocumentFile = view.FilePath,
        };
        dialog.ShowDialog();
    }

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    /// <summary>Opens help. The menu item's Tag names the page; without one, the first page opens.</summary>
    private void HelpMenuItem_Click(object sender, RoutedEventArgs e) =>
        ShowHelp((sender as FrameworkElement)?.Tag as string ?? HelpContent.FirstId);

    public void ShowHelp(string topicId) => HelpWindow.Open(this, topicId);

    private void OfferSetupCheck(string message)
    {
        MessageBoxResult answer = MessageBox.Show(
            this,
            message + "\n\nOpen the setup check? It shows what is installed and helps you install the rest.",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            ShowHelp(HelpContent.SetupId);
        }
    }

    private void ConvertMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var view = GetSelectedView();
        if (view is null)
        {
            MessageBox.Show(
                this,
                "Open or create a Markdown document first.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!PandocConverter.IsAvailable())
        {
            OfferSetupCheck("Convert / Export needs Pandoc, and Pandoc was not found on this computer.");
            return;
        }

        var dialog = new ConvertDialog(view.MarkdownText, view.DisplayName)
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void CloseTabMenuItem_Click(object sender, RoutedEventArgs e)
    {
        CloseCurrentTab();
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Tabs.SelectedItem is TabItem item && _views.TryGetValue(item, out var view))
        {
            UpdateWindowTitle(view);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            NewMenuItem_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
        {
            OpenMenuItem_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveMenuItem_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N)
        {
            QuickNoteMenuItem_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W)
        {
            CloseCurrentTab();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E)
        {
            OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.Edit);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.R)
        {
            OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.Research);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.T)
        {
            OpenSelectionAssistForCurrentTab(Ai.SelectionAssistAction.RedTeam);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.K)
        {
            OpenScienceCheckForCurrentTab();
            e.Handled = true;
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        // Ask about every tab before closing any. Cancel then leaves all of them open, also the ones
        // that were already answered.
        foreach (var tabItem in _views.Keys.ToList())
        {
            if (!_views[tabItem].IsDirty)
            {
                continue;
            }

            Tabs.SelectedItem = tabItem;
            if (!_views[tabItem].ConfirmDiscardOrSave())
            {
                e.Cancel = true;
                return;
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var view in _views.Values)
        {
            view.Cleanup();
        }

        _views.Clear();
        base.OnClosed(e);
    }
}
