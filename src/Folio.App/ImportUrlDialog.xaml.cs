using System.Windows;
using Folio.App.Ingest;

namespace Folio.App;

public partial class ImportUrlDialog : Window
{
    private bool _busy;

    public string? ResultMarkdown { get; private set; }

    public string? ResultDisplayName { get; private set; }

    public ImportUrlDialog()
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        Loaded += (_, _) => UrlBox.Focus();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        string url = (UrlBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            StatusText.Text = "Enter a URL.";
            return;
        }

        _busy = true;
        ImportButton.IsEnabled = false;
        StatusText.Text = "Fetching and reading the page… still working.";
        BusyBar.Visibility = Visibility.Visible;
        Cursor = System.Windows.Input.Cursors.Wait;

        try
        {
            DocumentIngestResult result = await UrlIngestService.IngestAsync(url);
            if (!result.Success || string.IsNullOrWhiteSpace(result.Markdown))
            {
                StatusText.Text = "Import failed.";
                MessageBox.Show(
                    this,
                    result.ErrorMessage ?? "This URL cannot be imported.",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            ResultMarkdown = result.Markdown;
            string label = string.IsNullOrWhiteSpace(result.SourceFileName)
                ? "URL (imported)"
                : $"{result.SourceFileName} (imported)";
            ResultDisplayName = label;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            ImportButton.IsEnabled = true;
            BusyBar.Visibility = Visibility.Collapsed;
            Cursor = null;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
