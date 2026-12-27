using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Folio.App.Library;
using Folio.App.Theme;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>
/// Hosts a single markdown document: editor + WebView2 preview, optional
/// FileSystemWatcher for saved files, and a per-tab temp folder for rendered HTML.
/// </summary>
public partial class MarkdownTabView : UserControl
{
    private readonly string _recoveryId = Guid.NewGuid().ToString("N");
    private string? _loadedBase;

    private const string AssetsHost = "Folio.assets";
    private const string SourceHost = "Folio.local";
    private const string RenderHost = "Folio.render";
    private const string UntitledName = "Untitled";

    public string? FilePath { get; private set; }

    /// <summary>
    /// Optional UI title override (e.g. "report.pdf (imported)"). Cleared when saved to a real path.
    /// </summary>
    public string? DisplayNameOverride { get; private set; }

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(DisplayNameOverride)
            ? DisplayNameOverride!
            : string.IsNullOrEmpty(FilePath) ? UntitledName : Path.GetFileName(FilePath);

    public string TitleForUi => IsDirty ? $"{DisplayName} *" : DisplayName;

    public bool IsDirty { get; private set; }

    public bool IsUntitled => string.IsNullOrEmpty(FilePath);

    public string MarkdownText => Editor?.Text ?? string.Empty;

    public string SelectedMarkdown => Editor?.SelectedText ?? string.Empty;

    public int SelectionStart => Editor?.SelectionStart ?? 0;

    public int SelectionLength => Editor?.SelectionLength ?? 0;

    public bool HasSelection => SelectionLength > 0 && !string.IsNullOrWhiteSpace(SelectedMarkdown);

    public event EventHandler? TitleChanged;
    public event EventHandler<string>? OpenMarkdownPathRequested;

    /// <summary>Raised from the editor context menu to edit, research, or red-team the selection.</summary>
    public event EventHandler<Ai.SelectionAssistAction>? SelectionAssistRequested;

    /// <summary>Raised from the editor context menu to check the selection locally, without a model.</summary>
    public event EventHandler? ScienceCheckRequested;

    private readonly string _renderDir;
    private string? _sourceDir;

    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _diskDebounceTimer;
    private DispatcherTimer? _editDebounceTimer;
    private bool _initialized;
    private double _pendingScrollY;
    private bool _disposed;
    private Exception? _sourceMappingError;
    private bool _suppressEditorEvents;
    private bool _ignoreDiskChanges;
    private bool _loadingFromDisk;

    public MarkdownTabView(string? filePath = null)
    {
        InitializeComponent();
        FolioTheme.Apply(this);

        FilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        _sourceDir = FilePath is null ? null : TryGetDirectory(FilePath);

        _renderDir = Path.Combine(Path.GetTempPath(), "Folio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_renderDir);

        _editDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _editDebounceTimer.Tick += EditDebounceTimer_Tick;

        Loaded += MarkdownTabView_Loaded;
    }

    public void FocusEditor()
    {
        Editor.Focus();
    }

    /// <summary>
    /// Replaces editor content (e.g. after Combine). Marks dirty by default.
    /// </summary>
    public void LoadText(string markdown, bool markDirty = true, string? displayNameOverride = null)
    {
        if (displayNameOverride is not null)
        {
            DisplayNameOverride = displayNameOverride;
        }

        _suppressEditorEvents = true;
        _loadingFromDisk = true;
        try
        {
            Editor.Text = markdown ?? string.Empty;
            SetDirty(markDirty);
        }
        finally
        {
            _loadingFromDisk = false;
            _suppressEditorEvents = false;
        }

        if (_initialized)
        {
            _ = RenderFromEditorAsync(preserveScroll: false);
        }

        if (markDirty)
        {
            RecoveryStore.Keep(_recoveryId, DisplayName, FilePath ?? SuggestedSavePath, Editor.Text ?? string.Empty, LibraryTarget);
        }

        FocusEditor();
        RaiseTitleChanged();
    }

    public void SetDisplayNameOverride(string? displayName)
    {
        DisplayNameOverride = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        RaiseTitleChanged();
    }

    /// <summary>
    /// Inserts Markdown at the caret without replacing the current selection.
    /// </summary>
    public void InsertMarkdown(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Editor is null)
        {
            return;
        }

        string insert = text.Trim();
        int index = Editor.SelectionStart + Editor.SelectionLength;
        if (index > 0 && index <= Editor.Text.Length && Editor.Text[index - 1] != '\n')
        {
            insert = "\n\n" + insert;
        }

        if (index < Editor.Text.Length && Editor.Text[index] != '\n')
        {
            insert += "\n\n";
        }

        Editor.Select(index, 0);
        Editor.SelectedText = insert;
        Editor.CaretIndex = index + insert.Length;
        FocusEditor();
    }

    /// <summary>
    /// Replaces [start, start+length) with <paramref name="replacement"/> only if the text there
    /// still equals <paramref name="expectedOriginal"/>. Goes through the TextBox so Ctrl+Z undoes it.
    /// </summary>
    public bool ReplaceRange(int start, int length, string expectedOriginal, string replacement)
    {
        if (Editor is null || start < 0 || length < 0 || start + length > Editor.Text.Length)
        {
            return false;
        }

        if (!string.Equals(Editor.Text.Substring(start, length), expectedOriginal, StringComparison.Ordinal))
        {
            return false;
        }

        Editor.Select(start, length);
        Editor.SelectedText = replacement ?? string.Empty;
        Editor.Select(start, (replacement ?? string.Empty).Length);
        FocusEditor();
        return true;
    }

    /// <summary>
    /// Adds a block below the paragraph where [start, start+length) ends, only if the text there
    /// still equals <paramref name="expectedOriginal"/>. Nothing is replaced, and Ctrl+Z undoes it.
    /// </summary>
    public bool InsertBelowRange(int start, int length, string expectedOriginal, string block)
    {
        string current = MarkdownText;
        if (start < 0 || length < 0 || start + length > current.Length ||
            !string.Equals(current.Substring(start, length), expectedOriginal, StringComparison.Ordinal))
        {
            return false;
        }

        // The next blank line, so a wrapped paragraph or a table stays in one piece.
        int end = start + expectedOriginal.TrimEnd().Length;
        var blankLine = System.Text.RegularExpressions.Regex.Match(current[end..], @"\r?\n[ \t]*(\r?\n|$)");
        int at = blankLine.Success ? end + blankLine.Index : current.Length;
        return ReplaceRange(at, 0, string.Empty, Environment.NewLine + Environment.NewLine + block.Trim());
    }

    private void Editor_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        bool enabled = HasSelection;
        AiEditMenuItem.IsEnabled = enabled;
        AiResearchMenuItem.IsEnabled = enabled;
        AiRedTeamMenuItem.IsEnabled = enabled;
        ScienceCheckMenuItem.IsEnabled = enabled;
    }

    private void ScienceCheckMenuItem_Click(object sender, RoutedEventArgs e) =>
        ScienceCheckRequested?.Invoke(this, EventArgs.Empty);

    private void AiEditMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectionAssistRequested?.Invoke(this, Ai.SelectionAssistAction.Edit);

    private void AiResearchMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectionAssistRequested?.Invoke(this, Ai.SelectionAssistAction.Research);

    private void AiRedTeamMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectionAssistRequested?.Invoke(this, Ai.SelectionAssistAction.RedTeam);

    public bool Save()
    {
        if (IsUntitled && LibraryTarget is { } target)
        {
            return SaveToLibraryItem(target);
        }

        if (IsUntitled)
        {
            // MainWindow intercepts untitled Save for library/project options.
            // Fallback if called directly (e.g. close-confirm): classic Save As.
            return SaveAs();
        }

        return WriteToPath(FilePath!);
    }

    /// <summary>The library item this tab was opened from. Save overwrites it instead of asking for a new file.</summary>
    public LibraryItemRef? LibraryTarget { get; set; }

    /// <summary>This text is now stored as a library item, so the tab belongs to it and is clean.</summary>
    public void BindLibraryItem(LibraryItemRef item, string title)
    {
        LibraryTarget = item;
        DisplayNameOverride = title;
        KeepResearchOrigin(item.ItemId);
        SetDirty(false);
        RaiseTitleChanged();
    }

    /// <summary>The research session that these notes came from.</summary>
    public string? ResearchOriginId { get; private set; }

    private bool _forgetOriginOnClose;

    public void SetResearchOrigin(OpenedNotes notes)
    {
        ResearchOriginId = notes.OriginId;
        _forgetOriginOnClose = !notes.SavedInLibrary;
    }

    /// <summary>Set when this text is a summary: what it was made from.</summary>
    public SummaryOrigin? SummaryOf { get; set; }

    /// <summary>The notes are stored somewhere, so the record of their sources stays as well.</summary>
    public void KeepResearchOrigin(string? libraryItemId = null)
    {
        _forgetOriginOnClose = false;
        if (libraryItemId is not null && ResearchOriginId is not null)
        {
            new ResearchOriginStore(LibraryStore.FromSettings()).KeepForItem(ResearchOriginId, libraryItemId);
        }

        if (libraryItemId is not null && SummaryOf is not null)
        {
            LibraryStore.FromSettings().RecordSummary(libraryItemId, SummaryOf);
        }
    }

    /// <summary>Where a recovered text came from, offered as the place to save it.</summary>
    public string? SuggestedSavePath { get; set; }

    private bool SaveToLibraryItem(LibraryItemRef target)
    {
        try
        {
            var store = LibraryStore.FromSettings();
            if (!LibraryItemSaver.Exists(store, target))
            {
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"\"{DisplayName}\" is no longer in the library. Choose where to save it.",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                LibraryTarget = null;
                return SaveAs();
            }

            if (_storedText is { } opened &&
                LibraryItemSaver.ChangedSince(store, target, opened) &&
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"\"{DisplayName}\" was changed outside this tab after you opened it.\n\n" +
                    "Save your text over it? The other text goes to the trash, so you can still restore it.",
                    "Folio",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return false;
            }

            string? file = LibraryItemSaver.FindOwnFile(store, target, out bool changedOutside);
            if (file is not null && changedOutside &&
                !LibraryContentIdentity.HintsMatch(file, store.GetItemTextPath(target.ProjectId, target.ItemId)))
            {
                MessageBoxResult answer = MessageBox.Show(
                    Window.GetWindow(this),
                    $"The library item is saved in either case. Its file was changed outside the library:\n\n{file}\n\n" +
                    "Overwrite that file as well?",
                    "Folio",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (answer == MessageBoxResult.Cancel)
                {
                    return false;
                }

                file = answer == MessageBoxResult.Yes ? file : null;
            }

            LibraryItemSaver.Save(store, target, Editor.Text ?? string.Empty, file);
            SetDirty(false);
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("SaveToLibraryItem", ex);
            MessageBox.Show(
                Window.GetWindow(this),
                $"Could not save \"{DisplayName}\":\n\n{ex.Message}",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private string SuggestedFileName()
    {
        if (!IsUntitled)
        {
            return Path.GetFileName(FilePath)!;
        }

        if (SuggestedSavePath is not null)
        {
            return Path.GetFileName(SuggestedSavePath);
        }

        string name = string.Concat(DisplayName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
        return (name.Length == 0 ? "Untitled" : name) + ".md";
    }

    public bool SaveAs()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save Markdown As...",
            Filter = "Markdown files (*.md)|*.md|Markdown files (*.markdown)|*.markdown|All files (*.*)|*.*",
            DefaultExt = ".md",
            AddExtension = true,
            FileName = SuggestedFileName(),
        };

        if ((FilePath ?? SuggestedSavePath) is { } knownPath)
        {
            try
            {
                string? directory = Path.GetDirectoryName(knownPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    dialog.InitialDirectory = directory;
                }
            }
            catch
            {
                // Ignore bad paths.
            }
        }

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return false;
        }

        string? chosenPath = dialog.FileName;
        if (string.IsNullOrWhiteSpace(chosenPath))
        {
            return false;
        }

        if (!WriteToPath(chosenPath))
        {
            return false;
        }

        SetFilePath(chosenPath);
        return true;
    }

    /// <summary>
    /// Binds the tab to a path already written by SaveWithLibraryDialog (marks clean).
    /// </summary>
    public void BindSavedPath(string path, string? savedMarkdown = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (PendingAssets is not null && savedMarkdown is not null)
        {
            // The save dialog already copied the figures and rewrote the links in the file it wrote.
            PendingAssets = null;
            Editor.Text = savedMarkdown;
        }

        SetFilePath(path);
        SetDirty(false);
    }

    /// <summary>
    /// Prompts to save when dirty. Returns false if the user cancelled.
    /// </summary>
    public bool ConfirmDiscardOrSave()
    {
        if (!IsDirty)
        {
            return true;
        }

        var result = MessageBox.Show(
            Window.GetWindow(this),
            $"Do you want to save changes to {DisplayName}?",
            "Folio",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        return result switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>Images that came with an imported scan and are not saved next to a .md file yet.</summary>
    public Folio.App.Ingest.ImportedAssets? PendingAssets { get; private set; }

    /// <summary>
    /// Attaches figures from an import. Until the text is saved, the preview reads them from the import folder.
    /// </summary>
    public void SetImportedAssets(Folio.App.Ingest.ImportedAssets? assets)
    {
        PendingAssets = assets;
        if (assets is null || !IsUntitled)
        {
            return;
        }

        _sourceDir = assets.Root;
        _sourceMappingError = null;
        if (_initialized && PreviewView.CoreWebView2 is not null && Directory.Exists(assets.Root))
        {
            TryMapSourceHost(PreviewView.CoreWebView2, assets.Root);
        }
    }

    private bool WriteToPath(string path)
    {
        try
        {
            _ignoreDiskChanges = true;
            string text = Editor.Text ?? string.Empty;
            if (PendingAssets is not null)
            {
                // Copy the figures next to the saved file and point the links at the copy.
                text = PendingAssets.CopyForSave(text, path);
                PendingAssets = null;
                Editor.Text = text;
            }

            File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            SetDirty(false);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                $"Could not save \"{path}\":\n\n{ex.Message}",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
        finally
        {
            // Allow the watcher a moment to settle before accepting external events again.
            Dispatcher.BeginInvoke(() => { _ignoreDiskChanges = false; }, DispatcherPriority.Background);
        }
    }

    private void SetFilePath(string path)
    {
        FilePath = path;
        DisplayNameOverride = null;
        _sourceDir = TryGetDirectory(path);
        _sourceMappingError = null;

        if (_initialized && PreviewView.CoreWebView2 is not null && _sourceDir is not null && Directory.Exists(_sourceDir))
        {
            TryMapSourceHost(PreviewView.CoreWebView2, _sourceDir);
        }

        TeardownWatcher();
        SetupWatcher();
        RaiseTitleChanged();
    }

    /// <summary>The text as it was last opened or saved, to see whether the document changed in the meantime.</summary>
    private string? _storedText;

    private void SetDirty(bool dirty)
    {
        if (!dirty)
        {
            _storedText = Editor.Text ?? string.Empty;
        }

        if (IsDirty == dirty)
        {
            return;
        }

        IsDirty = dirty;
        if (!dirty)
        {
            _forgetOriginOnClose = false;
            RecoveryStore.Forget(_recoveryId);
        }

        RaiseTitleChanged();
    }

    private void RaiseTitleChanged()
    {
        TitleChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string? TryGetDirectory(string path)
    {
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(path));
        }
        catch
        {
            return null;
        }
    }

    private async void MarkdownTabView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            await InitializeWebViewAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("InitializeWebViewAsync", ex);
            MessageBox.Show(
                $"Folio could not initialize the preview component (WebView2):\n\n{ex.Message}",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        try
        {
            if (!IsUntitled)
            {
                await LoadFromDiskIntoEditorAsync();
            }
            else
            {
                await RenderFromEditorAsync(preserveScroll: false);
            }

            SetupWatcher();
            FocusEditor();
        }
        catch (Exception ex)
        {
            await ShowFatalRenderErrorAsync(ex);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        var environment = await WebViewEnvironment.GetAsync();
        await PreviewView.EnsureCoreWebView2Async(environment);

        var core = PreviewView.CoreWebView2;

        string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        core.SetVirtualHostNameToFolderMapping(AssetsHost, assetsDir, CoreWebView2HostResourceAccessKind.DenyCors);
        core.SetVirtualHostNameToFolderMapping(RenderHost, _renderDir, CoreWebView2HostResourceAccessKind.DenyCors);

        if (_sourceDir is not null && Directory.Exists(_sourceDir))
        {
            TryMapSourceHost(core, _sourceDir);
        }

        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NavigationStarting += CoreWebView2_NavigationStarting;
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NavigationCompleted += CoreWebView2_NavigationCompleted;
        core.NewWindowRequested += CoreWebView2_NewWindowRequested;
    }

    private void TryMapSourceHost(CoreWebView2 core, string sourceDir)
    {
        try
        {
            core.SetVirtualHostNameToFolderMapping(SourceHost, sourceDir, CoreWebView2HostResourceAccessKind.DenyCors);
            return;
        }
        catch (Exception)
        {
            // Retry with extended-length path prefix.
        }

        try
        {
            string extendedPath = sourceDir.StartsWith(@"\\?\", StringComparison.Ordinal)
                ? sourceDir
                : @"\\?\" + sourceDir;
            core.SetVirtualHostNameToFolderMapping(SourceHost, extendedPath, CoreWebView2HostResourceAccessKind.DenyCors);
        }
        catch (Exception ex)
        {
            _sourceMappingError = ex;
        }
    }

    private async Task ShowFatalRenderErrorAsync(Exception ex)
    {
        CrashLog.Write("ShowFatalRenderErrorAsync", ex);

        try
        {
            string templatePath = Path.Combine(AppContext.BaseDirectory, "Assets", "template.html");
            string html = HtmlDocumentBuilder.BuildErrorPage(templatePath, "Unable to open file", DescribeError(ex));
            await WriteAndNavigateAsync(html);
        }
        catch
        {
            MessageBox.Show(
                $"Folio could not open this file:\n\n{ex.Message}",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        ExternalLinks.TryOpen(e.Uri);
    }

    private void CoreWebView2_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (string.Equals(uri.Host, RenderHost, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(uri.Host, SourceHost, StringComparison.OrdinalIgnoreCase))
        {
            // Nothing from the source folder is shown as a page here: an HTML file would run beside the document.
            e.Cancel = true;
            string relative = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
            try
            {
                if (_sourceDir is not null)
                {
                    string fullPath = Path.GetFullPath(Path.Combine(_sourceDir, relative));
                    if (relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                        relative.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenMarkdownPathRequested?.Invoke(this, fullPath);
                    }
                    else
                    {
                        ExternalLinks.TryOpenFile(fullPath);
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("PreviewLink", ex);
            }

            return;
        }

        e.Cancel = true;
        ExternalLinks.TryOpen(e.Uri);
    }

    private void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_pendingScrollY > 0)
        {
            double scrollY = _pendingScrollY;
            _pendingScrollY = 0;
            _ = PreviewView.CoreWebView2.ExecuteScriptAsync(
                $"window.scrollTo(0, {scrollY.ToString(CultureInfo.InvariantCulture)});");
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorEvents || _loadingFromDisk)
        {
            return;
        }

        SetDirty(true);
        _editDebounceTimer?.Stop();
        _editDebounceTimer?.Start();
    }

    private async void EditDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _editDebounceTimer?.Stop();
        if (IsDirty)
        {
            RecoveryStore.Keep(_recoveryId, DisplayName, FilePath ?? SuggestedSavePath, Editor.Text ?? string.Empty, LibraryTarget);
        }

        await RenderFromEditorAsync(preserveScroll: true);
    }

    private async Task LoadFromDiskIntoEditorAsync()
    {
        if (FilePath is null)
        {
            return;
        }

        if (!File.Exists(FilePath))
        {
            throw new FileNotFoundException("The file could not be found.", FilePath);
        }

        string markdownText = await ReadFileWithRetryAsync(FilePath);

        _loadingFromDisk = true;
        _suppressEditorEvents = true;
        try
        {
            Editor.Text = markdownText;
            SetDirty(false);
        }
        finally
        {
            _suppressEditorEvents = false;
            _loadingFromDisk = false;
        }

        await RenderFromEditorAsync(preserveScroll: false);
    }

    private async Task RenderFromEditorAsync(bool preserveScroll)
    {
        string templatePath = Path.Combine(AppContext.BaseDirectory, "Assets", "template.html");
        string html;
        string? shownBase = null;

        try
        {
            if (_sourceMappingError is not null && !IsUntitled)
            {
                throw new SourceFolderUnavailableException(_sourceMappingError);
            }

            string bodyHtml = MarkdownRenderer.ToHtml(Editor.Text ?? string.Empty);
            string baseHref = _sourceDir is not null
                ? $"https://{SourceHost}/"
                : $"https://{AssetsHost}/";
            shownBase = baseHref;
            if (preserveScroll && _loadedBase == baseHref && await TryReplaceContentAsync(bodyHtml))
            {
                return;
            }

            html = HtmlDocumentBuilder.BuildContentPage(templatePath, bodyHtml, baseHref);
        }
        catch (Exception ex)
        {
            html = HtmlDocumentBuilder.BuildErrorPage(templatePath, "Unable to preview", DescribeError(ex));
        }

        if (preserveScroll && PreviewView.CoreWebView2 is not null)
        {
            try
            {
                string result = await PreviewView.CoreWebView2.ExecuteScriptAsync("window.scrollY");
                if (double.TryParse(result, NumberStyles.Float, CultureInfo.InvariantCulture, out double scrollY))
                {
                    _pendingScrollY = scrollY;
                }
            }
            catch
            {
                // Skip scroll preservation.
            }
        }

        await WriteAndNavigateAsync(html);
        _loadedBase = shownBase;
    }

    /// <summary>
    /// Puts new content in the open page, so typing does not reload the preview each time. Returns
    /// false when the page is not ready; the caller then loads it in full.
    /// </summary>
    private async Task<bool> TryReplaceContentAsync(string bodyHtml)
    {
        if (PreviewView.CoreWebView2 is null)
        {
            return false;
        }

        try
        {
            string result = await PreviewView.CoreWebView2.ExecuteScriptAsync(
                "typeof window.folioShow === 'function' && window.folioShow(" +
                System.Text.Json.JsonSerializer.Serialize(bodyHtml) + ")");
            return result == "true";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private async Task WriteAndNavigateAsync(string html)
    {
        string indexPath = Path.Combine(_renderDir, "index.html");
        await File.WriteAllTextAsync(indexPath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        PreviewView.CoreWebView2?.Navigate($"https://{RenderHost}/index.html");
        RaiseTitleChanged();
    }

    private string DescribeError(Exception ex)
    {
        string pathLabel = FilePath ?? UntitledName;
        return ex switch
        {
            FileNotFoundException => $"The file \"{pathLabel}\" does not exist or could not be found.",
            DirectoryNotFoundException => $"The folder containing \"{pathLabel}\" could not be found.",
            UnauthorizedAccessException => $"Access to \"{pathLabel}\" was denied.",
            SourceFolderUnavailableException =>
                $"Folio could not access the folder containing \"{pathLabel}\" (its path may be too long for the preview component to use).",
            NotMarkdownFileException notMarkdown =>
                $"\"{pathLabel}\" looks like {notMarkdown.DetectedFormat}, not a Markdown file. Folio can only open plain-text Markdown (.md) files.",
            IOException => $"\"{pathLabel}\" could not be read (it may be in use by another program).",
            _ => $"An unexpected error occurred while opening \"{pathLabel}\": {ex.Message}",
        };
    }

    private sealed class SourceFolderUnavailableException(Exception inner)
        : Exception("The preview component could not access this file's folder.", inner);

    private sealed class NotMarkdownFileException(string detectedFormat)
        : Exception($"This looks like {detectedFormat}, not a Markdown file.")
    {
        public string DetectedFormat { get; } = detectedFormat;
    }

    private static async Task<string> ReadFileWithRetryAsync(string path)
    {
        Exception? last = null;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                byte[] bytes;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var memory = new MemoryStream())
                {
                    await stream.CopyToAsync(memory);
                    bytes = memory.ToArray();
                }

                string? binaryFormat = BinarySniffer.DetectBinaryFormat(bytes);
                if (binaryFormat is not null)
                {
                    throw new NotMarkdownFileException(binaryFormat);
                }

                return MarkdownFileReader.DecodeText(bytes);
            }
            catch (IOException ex)
            {
                last = ex;
                await Task.Delay(100);
            }
        }

        throw last ?? new IOException($"Unable to read \"{path}\".");
    }

    private void SetupWatcher()
    {
        if (FilePath is null || _sourceDir is null || !Directory.Exists(_sourceDir))
        {
            return;
        }

        string fileName = Path.GetFileName(FilePath);

        try
        {
            _watcher = new FileSystemWatcher(_sourceDir, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            };

            _watcher.Changed += OnFileChangedOnDisk;
            _watcher.Created += OnFileChangedOnDisk;
            _watcher.Renamed += OnFileChangedOnDisk;
            _watcher.Deleted += OnFileChangedOnDisk;
            _watcher.Error += OnWatcherError;

            _diskDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _diskDebounceTimer.Tick += DiskDebounceTimer_Tick;

            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void TeardownWatcher()
    {
        try { _diskDebounceTimer?.Stop(); } catch { }
        _diskDebounceTimer = null;

        if (_watcher is null)
        {
            return;
        }

        try
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnFileChangedOnDisk;
            _watcher.Created -= OnFileChangedOnDisk;
            _watcher.Renamed -= OnFileChangedOnDisk;
            _watcher.Deleted -= OnFileChangedOnDisk;
            _watcher.Error -= OnWatcherError;
            _watcher.Dispose();
        }
        catch { }

        _watcher = null;
    }

    private async void DiskDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _diskDebounceTimer?.Stop();

        if (_ignoreDiskChanges || IsDirty || IsUntitled)
        {
            return;
        }

        try
        {
            await LoadFromDiskIntoEditorAsync();
        }
        catch
        {
            // External reload is best-effort.
        }
    }

    private void OnFileChangedOnDisk(object sender, FileSystemEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_ignoreDiskChanges || IsDirty)
            {
                return;
            }

            _diskDebounceTimer?.Stop();
            _diskDebounceTimer?.Start();
        });
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Ignore watcher buffer overflows.
    }

    public void Cleanup()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RecoveryStore.Forget(_recoveryId);
        if (_forgetOriginOnClose && ResearchOriginId is not null)
        {
            // Notes that were thrown away leave nothing behind.
            new ResearchOriginStore(LibraryStore.FromSettings()).Forget(ResearchOriginId);
        }

        try { _editDebounceTimer?.Stop(); } catch { }
        TeardownWatcher();

        try { PreviewView.Dispose(); } catch { }

        try
        {
            if (Directory.Exists(_renderDir))
            {
                Directory.Delete(_renderDir, recursive: true);
            }
        }
        catch { }
    }
}
