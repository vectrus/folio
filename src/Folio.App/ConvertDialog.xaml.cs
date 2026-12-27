using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Navigation;
using Microsoft.Win32;

namespace Folio.App;

public partial class ConvertDialog : Window
{
    private readonly string _markdown;
    private readonly string _defaultBaseName;
    private bool _busy;

    public ConvertDialog(string markdown, string displayName)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);

        _markdown = markdown ?? string.Empty;
        _defaultBaseName = Path.GetFileNameWithoutExtension(
            string.IsNullOrWhiteSpace(displayName) ? "Untitled" : displayName);

        foreach (string format in PandocConverter.SupportedFormats)
        {
            FormatCombo.Items.Add(format.ToUpperInvariant());
        }

        FormatCombo.SelectedIndex = 0;
        FormatCombo.SelectionChanged += (_, _) =>
        {
            SuggestOutputPathIfEmptyOrMatching();
            UpdatePdfHint();
        };
        SuggestOutputPathIfEmptyOrMatching(force: true);
        UpdatePdfHint();
    }

    private string SelectedFormat =>
        FormatCombo.SelectedItem?.ToString()?.ToLowerInvariant() ?? "docx";

    private void UpdatePdfHint()
    {
        HintText.Visibility = SelectedFormat == "pdf" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SuggestOutputPathIfEmptyOrMatching(bool force = false)
    {
        string format = SelectedFormat;
        string suggested = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            $"{_defaultBaseName}.{format}");

        if (force || string.IsNullOrWhiteSpace(OutputPathBox.Text))
        {
            OutputPathBox.Text = suggested;
            return;
        }

        try
        {
            string current = OutputPathBox.Text.Trim();
            string dir = Path.GetDirectoryName(current) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string name = Path.GetFileNameWithoutExtension(current);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = _defaultBaseName;
            }

            OutputPathBox.Text = Path.Combine(dir, $"{name}.{format}");
        }
        catch
        {
            OutputPathBox.Text = suggested;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        string format = SelectedFormat;
        var dialog = new SaveFileDialog
        {
            Title = "Export As...",
            Filter = BuildFilter(format),
            DefaultExt = "." + format,
            AddExtension = true,
            FileName = Path.GetFileName(OutputPathBox.Text),
        };

        try
        {
            string? dir = Path.GetDirectoryName(OutputPathBox.Text);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                dialog.InitialDirectory = dir;
            }
        }
        catch
        {
            // Ignore.
        }

        if (dialog.ShowDialog(this) == true)
        {
            OutputPathBox.Text = dialog.FileName;
            string ext = Path.GetExtension(dialog.FileName).TrimStart('.').ToLowerInvariant();
            for (int i = 0; i < FormatCombo.Items.Count; i++)
            {
                if (string.Equals(FormatCombo.Items[i]?.ToString(), ext, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(FormatCombo.Items[i]?.ToString(), ext.ToUpperInvariant(), StringComparison.OrdinalIgnoreCase))
                {
                    FormatCombo.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private static string BuildFilter(string format) => format switch
    {
        "docx" => "Word document (*.docx)|*.docx|All files (*.*)|*.*",
        "pdf" => "PDF (*.pdf)|*.pdf|All files (*.*)|*.*",
        "html" => "HTML (*.html)|*.html|All files (*.*)|*.*",
        "odt" => "OpenDocument Text (*.odt)|*.odt|All files (*.*)|*.*",
        "rtf" => "Rich Text Format (*.rtf)|*.rtf|All files (*.*)|*.*",
        "tex" => "LaTeX (*.tex)|*.tex|All files (*.*)|*.*",
        "epub" => "EPUB (*.epub)|*.epub|All files (*.*)|*.*",
        _ => "All files (*.*)|*.*",
    };

    private void LatexLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // Best effort.
        }

        e.Handled = true;
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        string outputPath = OutputPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            StatusText.Text = "Choose an output path.";
            return;
        }

        _busy = true;
        ConvertButton.IsEnabled = false;
        StatusText.Text = "Converting…";
        Cursor = System.Windows.Input.Cursors.Wait;

        try
        {
            var result = await PandocConverter.ConvertAsync(_markdown, outputPath, SelectedFormat);
            if (!result.Success)
            {
                StatusText.Text = result.ErrorMessage ?? "Conversion failed.";
                MessageBox.Show(
                    this,
                    result.ErrorMessage ?? "Conversion failed.",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            string engineNote = string.IsNullOrWhiteSpace(result.EngineUsed)
                ? string.Empty
                : $"\nEngine: {result.EngineUsed}";

            StatusText.Text = $"Saved: {result.OutputPath}{engineNote}";
            var open = MessageBox.Show(
                this,
                $"Converted successfully.{engineNote}\n\n{result.OutputPath}\n\nOpen containing folder?",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (open == MessageBoxResult.Yes && result.OutputPath is not null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.OutputPath}\"")
                    {
                        UseShellExecute = true,
                    });
                }
                catch
                {
                    // Best effort.
                }
            }

            DialogResult = true;
            Close();
        }
        finally
        {
            _busy = false;
            ConvertButton.IsEnabled = true;
            Cursor = null;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
