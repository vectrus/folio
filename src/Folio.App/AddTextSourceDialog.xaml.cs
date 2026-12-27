using System.Windows;

namespace Folio.App;

public partial class AddTextSourceDialog : Window
{
    public string ResultTitle { get; private set; } = string.Empty;
    public string ResultMarkdown { get; private set; } = string.Empty;

    public AddTextSourceDialog()
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        Loaded += (_, _) =>
        {
            TryPrefillFromClipboard();
            BodyBox.Focus();
        };
    }

    private void PasteClipboard_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadClipboard(out string text))
        {
            StatusText.Text = "The clipboard has no text to paste.";
            return;
        }

        BodyBox.Text = text;
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            TitleBox.Text = SessionSourceIngest.GuessPastedTitle(text);
        }

        StatusText.Text = "Clipboard text pasted. Edit it if needed, then add it as a source.";
        BodyBox.Focus();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        string markdown = BodyBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(markdown))
        {
            StatusText.Text = "Paste some text or Markdown first.";
            return;
        }

        ResultMarkdown = markdown.Trim();
        ResultTitle = string.IsNullOrWhiteSpace(TitleBox.Text)
            ? SessionSourceIngest.GuessPastedTitle(ResultMarkdown)
            : TitleBox.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void TryPrefillFromClipboard()
    {
        if (!string.IsNullOrWhiteSpace(BodyBox.Text) || !TryReadClipboard(out string text))
        {
            return;
        }

        BodyBox.Text = text;
        TitleBox.Text = SessionSourceIngest.GuessPastedTitle(text);
        StatusText.Text = "Clipboard text is ready. Edit it if needed, then add it as a source.";
    }

    private static bool TryReadClipboard(out string text)
    {
        text = string.Empty;
        try
        {
            if (!Clipboard.ContainsText())
            {
                return false;
            }

            text = Clipboard.GetText() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(text);
        }
        catch
        {
            return false;
        }
    }
}
