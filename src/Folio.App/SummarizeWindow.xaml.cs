using System.Windows;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App;

public partial class SummarizeWindow : Window
{
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly Action<string> _openNotesTab;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private SummarizeResult? _result;

    public SummarizeWindow(string documentTitle, string documentMarkdown, Action<string> openNotesTab)
    {
        InitializeComponent();
        _documentTitle = documentTitle;
        _documentMarkdown = documentMarkdown;
        _openNotesTab = openNotesTab;

        var settings = AppSettings.Load();
        HeaderText.Text =
            $"Document: {documentTitle}\n" +
            $"Model A summarizes · Model B fact-checks\n" +
            $"A: {settings.ModelADisplay} · B: {settings.ModelBDisplay}";

        if (!settings.CanRedTeam())
        {
            StatusText.Text =
                "Summarize needs API keys for both Model A and Model B. Configure them under Edit → Settings…";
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
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var settings = AppSettings.Load();
        if (!settings.CanRedTeam())
        {
            MessageBox.Show(this, "Configure keys for both Model A and Model B in Settings.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _busy = true;
        SetBusyUi(true);
        _cts = new CancellationTokenSource();
        PreviewBox.Text = string.Empty;
        _result = null;

        try
        {
            var progress = new Progress<string>(msg => StatusText.Text = msg);
            var service = new SummarizeService(settings);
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

    private void SaveLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_result is null || string.IsNullOrWhiteSpace(_result.Markdown))
        {
            return;
        }

        var dialog = new SaveToLibraryDialog(
            $"Summary: {_documentTitle}",
            _result.Markdown,
            LibraryItemKind.Summarize,
            createdBy: LibraryCreatedBy.Summarize)
        {
            Owner = this,
        };

        if (dialog.ShowDialog() == true)
        {
            StatusText.Text = $"Saved to library project \"{dialog.SavedProjectName}\".";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _cts is not null)
        {
            _cts.Cancel();
            StatusText.Text = "Cancelling…";
            return;
        }

        Close();
    }

    private void SetBusyUi(bool busy)
    {
        StartButton.IsEnabled = !busy;
        NotesButton.IsEnabled = !busy && _result is not null;
        SaveLibraryButton.IsEnabled = !busy && _result is not null;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }
}
