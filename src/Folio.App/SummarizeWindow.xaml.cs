using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Theme;

namespace Folio.App;

public partial class SummarizeWindow : Window
{
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly Action<string> _openNotesTab;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _uiReady;
    private bool _suppressPairEvents;
    private SummarizeResult? _result;

    public SummarizeWindow(string documentTitle, string documentMarkdown, Action<string> openNotesTab)
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        _documentTitle = documentTitle;
        _documentMarkdown = documentMarkdown;
        _openNotesTab = openNotesTab;
        _uiReady = true;

        InitModelPairCombos();
        RefreshHeader();

        var settings = AppSettings.Load();
        if (!settings.CanRedTeam())
        {
            StatusText.Text = ModelPairUi.DualModelNeedKeysMessage("Summarize");
            StartButton.IsEnabled = false;
        }
        else if (string.IsNullOrWhiteSpace(documentMarkdown))
        {
            StatusText.Text = "This tab has no text to summarize.";
            StartButton.IsEnabled = false;
        }
        else
        {
            int maxInput = settings.ClampMaxInputCharacters();
            StatusText.Text = documentMarkdown.Length > maxInput
                ? $"Document is {documentMarkdown.Length:N0} characters (limit {maxInput:N0}) — will use chunked map-reduce."
                : "Ready. Summarize produces a short Markdown notes tab you can Convert afterward.";
            RefreshStartAvailability();
        }
    }

    private void InitModelPairCombos()
    {
        var settings = AppSettings.Load();
        _suppressPairEvents = true;
        ModelPairUi.FillPairCombos(PrimaryModelCombo, PartnerModelCombo, settings, settings.SummarizePair());
        _suppressPairEvents = false;
    }

    private ModelPair SelectedPair() =>
        ModelPairUi.SelectedPair(PrimaryModelCombo, PartnerModelCombo, AppSettings.Load());

    private void ModelPair_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _suppressPairEvents)
        {
            return;
        }

        RefreshHeader();
        RefreshStartAvailability();
    }

    private void RefreshStartAvailability()
    {
        if (string.IsNullOrWhiteSpace(_documentMarkdown))
        {
            return;
        }

        var settings = AppSettings.Load();
        ModelPair pair = SelectedPair();
        StartButton.IsEnabled = !_busy && settings.CanUsePair(pair);
        if (!settings.CanUsePair(pair) && !_busy)
        {
            StatusText.Text = ModelPairUi.PairNeedKeysMessage(settings, pair);
        }
    }

    private void RefreshHeader()
    {
        var settings = AppSettings.Load();
        ModelPair pair = SelectedPair();
        SessionHeader.Show(HeaderText, _documentTitle, ModelPairUi.HeaderLine(settings, pair));
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var settings = AppSettings.Load();
        ModelPair pair = SelectedPair();
        if (!settings.CanUsePair(pair))
        {
            MessageBox.Show(this, ModelPairUi.PairNeedKeysMessage(settings, pair), "Folio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        settings.RememberSummarizePair(pair);
        try { settings.Save(); } catch { /* best effort */ }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();
        PreviewBox.Text = string.Empty;
        _result = null;

        try
        {
            var progress = new Progress<string>(msg => StatusText.Text = msg);
            var service = new SummarizeService(settings, pair: pair);
            _result = await service.SummarizeAsync(
                _documentTitle,
                _documentMarkdown,
                _cts.Token,
                maxInputCharacters: null,
                progress);

            PreviewBox.Text = _result.Markdown;
            StatusText.Text = _result.UsedChunking
                ? $"Done (chunked, {_result.ChunkCount} chunks, {_result.ModelCallCount} model calls)."
                : $"Done ({_result.ModelCallCount} model calls).";
            NotesButton.IsEnabled = true;
            SaveLibraryButton.IsEnabled = true;
            StartButton.Content = "Summarize again";
            StartButton.Style = (Style)FindResource("FolioStandardButton");
            NotesButton.Style = (Style)FindResource("FolioPrimaryButton");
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
            SetBusyUi(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        if (_result is null || string.IsNullOrWhiteSpace(_result.Markdown))
        {
            return;
        }

        _openNotesTab(_result.Markdown);
        DialogResult = true;
        Close();
    }

    /// <summary>The library item that the summarized text comes from.</summary>
    public LibraryItemRef? DocumentItem { get; init; }

    /// <summary>The file that the tab was opened from.</summary>
    public string? DocumentFile { get; init; }

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_result is null || string.IsNullOrWhiteSpace(_result.Markdown))
        {
            return;
        }

        var origin = SummaryOrigin.FindOrUnknown(DocumentItem, DocumentFile, _documentMarkdown);
        var dialog = new SaveToLibraryDialog(
            $"Summary: {_documentTitle}",
            _result.Markdown,
            LibraryItemKind.Summarize,
            preferredProjectId: origin.Source?.ProjectId,
            derivedFromItemIds: origin.Source is { } source ? [source.ItemId] : null,
            createdBy: LibraryCreatedBy.Summarize)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            if (dialog.SavedItem is { } saved)
            {
                LibraryStore.FromSettings().RecordSummary(saved.Id, origin);
            }

            StatusText.Text = $"Saved to library project \"{dialog.SavedProjectName}\".";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => TryCloseWindow();

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _cts is not null)
        {
            _cts.Cancel();
            StatusText.Text = "Stopping… The window stays open.";
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            TryCloseWindow();
        }
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_busy && !SessionRoundUi.ConfirmStopAndClose(this))
        {
            e.Cancel = true;
            return;
        }

        if (_busy)
        {
            _cts?.Cancel();
        }
    }

    private void TryCloseWindow()
    {
        if (_busy && !SessionRoundUi.ConfirmStopAndClose(this))
        {
            return;
        }

        if (_busy)
        {
            _cts?.Cancel();
        }

        Close();
    }

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy && AppSettings.Load().CanUsePair(SelectedPair());
        PrimaryModelCombo.IsEnabled = !busy;
        PartnerModelCombo.IsEnabled = !busy;
        NotesButton.IsEnabled = !busy && _result is not null;
        SaveLibraryButton.IsEnabled = !busy && _result is not null;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RoundProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Cursor = null;
    }
}
