using System.Windows;
using System.Windows.Media;
using Folio.App.Science;

namespace Folio.App;

/// <summary>What to check, and what the calling screen allows with the report. A null action hides its button.</summary>
public sealed record ScienceCheckRequest(string Document, string Scope, string Text)
{
    public Action<string>? OpenNotes { get; init; }

    /// <summary>Puts the report in the document; false when the document changed in the meantime.</summary>
    public Func<string, bool>? InsertAfterSelection { get; init; }

    public Action<ScienceCheckReport>? AddAsSource { get; init; }

    public bool CanResearchUnchecked { get; init; }
}

/// <summary>Shows a local check. It never calls a model and never edits the document without a confirmation.</summary>
public partial class ScienceCheckWindow : Window
{
    private readonly ScienceCheckRequest _request;

    public ScienceCheckWindow(ScienceCheckRequest request)
    {
        _request = request ?? throw new ArgumentNullException(nameof(request));
        InitializeComponent();
        Theme.FolioDialogTheme.Apply(this);

        ScopeText.Text = $"{request.Document} · {request.Scope}";
        CheckedTextBox.Text = request.Text;
        NotesTabButton.Visibility = Shown(request.OpenNotes is not null);
        InsertButton.Visibility = Shown(request.InsertAfterSelection is not null);
        AddSourceButton.Visibility = Shown(request.AddAsSource is not null);
        ResearchUncheckedButton.Visibility = Shown(request.CanResearchUnchecked);
        ConfirmInsert = AskBeforeInsert;
    }

    public ScienceCheckReport? Report { get; private set; }

    /// <summary>True when the person asked to research what stayed unchecked. The caller opens that window.</summary>
    public bool ResearchRequested { get; private set; }

    internal Func<bool> ConfirmInsert { get; set; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var (report, error) = await Task.Run(() => RunCheck(_request));
        ShowResult(report, error);
    }

    /// <summary>The same check without waiting for the window to be shown.</summary>
    internal void CheckNow()
    {
        var (report, error) = RunCheck(_request);
        ShowResult(report, error);
    }

    private static (ScienceCheckReport? Report, string? Error) RunCheck(ScienceCheckRequest request)
    {
        try
        {
            var load = ScienceCatalog.LoadDefault();
            return load.Catalog is null
                ? (null, load.Error ?? "The science pack could not be read.")
                : (new ScienceCheckService(load.Catalog).Check(request.Text, request.Document, request.Scope), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private void ShowResult(ScienceCheckReport? report, string? error)
    {
        Report = report;
        if (report is null)
        {
            SummaryText.Text = "This text could not be checked.";
            StatusText.Text = error ?? string.Empty;
            ActionPanel.Visibility = Visibility.Collapsed;
            ResultTabs.Visibility = Visibility.Collapsed;
            return;
        }

        SummaryText.Text = report.Summary;
        ReportBox.Text = report.ToMarkdown();
        ResultList.ItemsSource = report.Rows
            .Select(r => (r.Start, Line: new ScienceResultLine(r.Status, r.Claim, r.LocalResult, r.Note)))
            .Concat(report.Unchecked.Select(u =>
                (u.Start, Line: new ScienceResultLine(ScienceCheckStatus.NotCheckedLocally, u.Passage, string.Empty, u.Reason))))
            .OrderBy(x => x.Start)
            .Select(x => x.Line)
            .ToList();

        CopyButton.IsEnabled = true;
        NotesTabButton.IsEnabled = true;
        InsertButton.IsEnabled = true;
        AddSourceButton.IsEnabled = true;
        ResearchUncheckedButton.IsEnabled = report.OpenClaims.Count > 0;
        StatusText.Text = report.UnreadCharacters > 0
            ? $"The last {report.UnreadCharacters:N0} characters were not read. Check them as a separate selection."
            : string.Empty;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportBox.Text);
            StatusText.Text = "Report copied.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            StatusText.Text = "The clipboard is in use by another program. Try again.";
        }
    }

    private void NotesTab_Click(object sender, RoutedEventArgs e) => OpenNotes();

    private void Insert_Click(object sender, RoutedEventArgs e) => InsertReport();

    private void AddSource_Click(object sender, RoutedEventArgs e) => AddAsSource();

    internal void OpenNotes()
    {
        if (Report is null || _request.OpenNotes is null)
        {
            return;
        }

        _request.OpenNotes(ReportBox.Text);
        NotesTabButton.IsEnabled = false;
        StatusText.Text = "Report opened in a new tab.";
    }

    internal void InsertReport()
    {
        if (Report is null || _request.InsertAfterSelection is null || !ConfirmInsert())
        {
            return;
        }

        if (_request.InsertAfterSelection(ReportBox.Text))
        {
            InsertButton.IsEnabled = false;
            StatusText.Text = "Report inserted. Ctrl+Z in the editor undoes it.";
        }
        else
        {
            StatusText.Text = "The document changed since the check, so nothing was inserted.";
        }
    }

    internal void AddAsSource()
    {
        if (Report is null || _request.AddAsSource is null)
        {
            return;
        }

        _request.AddAsSource(Report);
        AddSourceButton.IsEnabled = false;
        StatusText.Text = "Added as a session source. Nothing was started.";
    }

    internal void ResearchUnchecked_Click(object sender, RoutedEventArgs e)
    {
        if (Report is null || Report.OpenClaims.Count == 0)
        {
            return;
        }

        ResearchRequested = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private bool AskBeforeInsert() =>
        MessageBox.Show(
            this,
            "Insert the report in your document, below the line where the selection ends?",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>One line in the result list. The status is always written out; the colour only helps.</summary>
public sealed class ScienceResultLine(ScienceCheckStatus status, string claim, string localResult, string note)
{
    private static readonly Brush GoodBack = Frozen(0xE6, 0xF3, 0xF1);
    private static readonly Brush GoodInk = Frozen(0x0B, 0x5F, 0x59);
    private static readonly Brush BadBack = Frozen(0xFD, 0xEC, 0xEA);
    private static readonly Brush BadInk = Frozen(0x9B, 0x1C, 0x1C);
    private static readonly Brush OpenBack = Frozen(0xEE, 0xF0, 0xF3);
    private static readonly Brush OpenInk = Frozen(0x4A, 0x54, 0x63);

    public string Status { get; } = status.Label();
    public string Claim { get; } = claim;
    public string LocalResult { get; } = localResult.Length == 0 ? string.Empty : "Local result: " + localResult;
    public string Note { get; } = note;
    public Visibility LocalResultVisibility => LocalResult.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoteVisibility => Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Brush Background { get; } = status switch
    {
        ScienceCheckStatus.Agrees or ScienceCheckStatus.RoundedAgreement => GoodBack,
        ScienceCheckStatus.Disagrees or ScienceCheckStatus.UnitMismatch => BadBack,
        _ => OpenBack,
    };

    public Brush Foreground { get; } = status switch
    {
        ScienceCheckStatus.Agrees or ScienceCheckStatus.RoundedAgreement => GoodInk,
        ScienceCheckStatus.Disagrees or ScienceCheckStatus.UnitMismatch => BadInk,
        _ => OpenInk,
    };

    public override string ToString() => $"{Status}: {Claim}";

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
