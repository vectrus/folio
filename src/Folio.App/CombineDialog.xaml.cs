using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Microsoft.Win32;

namespace Folio.App;

public partial class CombineDialog : Window
{
    public sealed class FileEntry
    {
        public required CombineSource Source { get; init; }

        public string Display => Source.IsFromPath
            ? Source.Path!
            : $"{Source.Title}  (open tab)";
    }

    private readonly ObservableCollection<FileEntry> _files = new();
    private readonly IReadOnlyList<CombineSource> _openTabs;
    private CancellationTokenSource? _cts;
    private bool _busy;

    /// <summary>Combined markdown produced on success.</summary>
    public string? ResultMarkdown { get; private set; }

    public CombineDialog(IEnumerable<CombineSource>? openTabs = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _openTabs = openTabs?.ToList() ?? [];
        FileList.ItemsSource = _files;
        Loaded += (_, _) => RefreshAiAvailability();
    }

    private void CombineModel_Changed(object sender, SelectionChangedEventArgs e) =>
        RefreshAiAvailability(keepCombo: true);

    private void AiCheck_Changed(object sender, RoutedEventArgs e)
    {
        AiOptionsPanel.Visibility = AiCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshAiAvailability(bool keepCombo = false)
    {
        var settings = AppSettings.Load();
        if (!keepCombo)
        {
            ModelPairUi.FillSlotCombo(CombineModelCombo, settings, settings.NormalizeSlot(settings.CombineSlot));
        }

        ModelSlot slot = ModelPairUi.SelectedSlot(CombineModelCombo, settings.NormalizeSlot(settings.CombineSlot));
        bool hasKey = settings.CanUseSlot(slot);
        AiCheck.IsEnabled = hasKey;
        CombineModelCombo.IsEnabled = true;
        if (!hasKey)
        {
            AiCheck.IsChecked = false;
            AiHint.Text =
                settings.DescribeSlotBlocker(slot);
        }
        else
        {
            AiHint.Text =
                $"Using {settings.RoleDisplay(slot)} via {settings.DescribeKeySource(settings.ProviderOf(slot))}";
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add documents to combine",
            Filter =
                "Supported documents (*.md;*.markdown;*.docx;*.pdf)|*.md;*.markdown;*.docx;*.pdf|" +
                "Markdown files (*.md;*.markdown)|*.md;*.markdown|" +
                "Word documents (*.docx)|*.docx|" +
                "PDF files (*.pdf)|*.pdf|" +
                "All files (*.*)|*.*",
            Multiselect = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            foreach (string path in dialog.FileNames)
            {
                AddSource(CombineSource.FromPath(path));
            }
        }
    }

    private void AddOpenTabs_Click(object sender, RoutedEventArgs e)
    {
        if (_openTabs.Count == 0)
        {
            MessageBox.Show(
                this,
                "No open tabs with text to add.",
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        foreach (CombineSource source in _openTabs)
        {
            AddSource(source);
        }
    }

    private void AddSource(CombineSource source)
    {
        if (_files.Any(f => string.Equals(f.Source.DisplayKey, source.DisplayKey, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _files.Add(new FileEntry { Source = source });
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is FileEntry entry)
        {
            _files.Remove(entry);
        }
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        int index = FileList.SelectedIndex;
        if (index <= 0)
        {
            return;
        }

        _files.Move(index, index - 1);
        FileList.SelectedIndex = index - 1;
    }

    private void Down_Click(object sender, RoutedEventArgs e)
    {
        int index = FileList.SelectedIndex;
        if (index < 0 || index >= _files.Count - 1)
        {
            return;
        }

        _files.Move(index, index + 1);
        FileList.SelectedIndex = index + 1;
    }

    private async void Combine_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_files.Count == 0)
        {
            StatusText.Text = "Add at least one document (.md, .docx, or .pdf), or an open tab.";
            return;
        }

        _busy = true;
        CombineButton.IsEnabled = false;
        CancelButton.Content = "Cancel";
        _cts = new CancellationTokenSource();
        Cursor = System.Windows.Input.Cursors.Wait;

        try
        {
            StatusText.Text = "Combining…";
            CombineResult combineResult = await MarkdownCombiner.CombineAsync(
                _files.Select(f => f.Source).ToList(),
                _cts.Token);

            if (!combineResult.Success || string.IsNullOrWhiteSpace(combineResult.Markdown))
            {
                string failMessage = combineResult.ErrorMessage ?? "Combine failed.";
                StatusText.Text = "Combine failed.";
                MessageBox.Show(this, failMessage, "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (combineResult.Skipped.Count > 0)
            {
                string skippedSummary = string.Join(
                    "\n\n",
                    combineResult.Skipped.Select(s => $"• {s.FileName}: {s.Reason}"));

                MessageBox.Show(
                    this,
                    $"Skipped {combineResult.Skipped.Count} file(s); continuing with {combineResult.IncludedFileNames.Count} document(s):\n\n{skippedSummary}",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            string combined = combineResult.Markdown!;

            bool useAi = AiCheck.IsChecked == true && AiCheck.IsEnabled;
            if (useAi)
            {
                StatusText.Text = "AI rewriting…";
                try
                {
                    var settings = AppSettings.Load();
                    ModelSlot slot = ModelPairUi.SelectedSlot(CombineModelCombo, settings.NormalizeSlot(settings.CombineSlot));
                    settings.CombineSlot = slot;
                    try { settings.Save(); } catch { /* best effort */ }
                    var ai = new AiCoherenceService();
                    combined = await ai.MakeCoherentAsync(combined, settings, _cts.Token, slot);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        this,
                        $"AI coherence failed. Opening the naive combine instead.\n\n{ex.Message}",
                        "Folio",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }

            ResultMarkdown = combined;
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            CombineButton.IsEnabled = true;
            Cursor = null;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _cts is not null)
        {
            _cts.Cancel();
            StatusText.Text = "Cancelling…";
            return;
        }

        DialogResult = false;
        Close();
    }
}
