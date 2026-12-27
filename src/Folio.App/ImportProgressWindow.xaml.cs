using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Folio.App.Ingest;

namespace Folio.App;

/// <summary>
/// Small "still working" window for imports: an animated bar, what Folio is doing now, how long it has been
/// running, and Cancel. Closing the window cancels the import.
/// </summary>
public partial class ImportProgressWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DateTime _started = DateTime.Now;
    private bool _finished;

    private ImportProgressWindow(string title)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        TitleText.Text = title;
        StatusText.Text = "Starting…";
        _timer.Tick += (_, _) => UpdateElapsed();
        UpdateElapsed();
        _timer.Start();
    }

    /// <summary>Shows the window while <paramref name="work"/> runs and closes it afterwards.</summary>
    public static async Task<T> RunAsync<T>(
        Window? owner,
        string title,
        Func<IProgress<ImportProgress>, CancellationToken, Task<T>> work)
    {
        var window = new ImportProgressWindow(title);
        if (owner is { IsLoaded: true })
        {
            window.Owner = owner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.Show();
        var progress = new Progress<ImportProgress>(window.Apply);
        try
        {
            return await work(progress, window._cts.Token);
        }
        finally
        {
            window._finished = true;
            window._timer.Stop();
            window.Close();
        }
    }

    private void Apply(ImportProgress p)
    {
        StatusText.Text = p.Message;
        if (p.Fraction is double f)
        {
            Bar.IsIndeterminate = false;
            Bar.Value = Math.Clamp(f, 0, 1);
            PercentText.Text = $"{Bar.Value:P0}";
        }
        else
        {
            Bar.IsIndeterminate = true;
            PercentText.Text = string.Empty;
        }
    }

    private void UpdateElapsed()
    {
        TimeSpan t = DateTime.Now - _started;
        ElapsedText.Text = t.TotalHours >= 1
            ? $"Running for {(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"Running for {t.Minutes:00}:{t.Seconds:00}";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        StatusText.Text = "Cancelling…";
        Bar.IsIndeterminate = true;
        _cts.Cancel();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_finished)
        {
            // Closing with the X behaves like Cancel; the window closes when the work stops.
            e.Cancel = true;
            Cancel_Click(this, new RoutedEventArgs());
        }

        base.OnClosing(e);
    }
}
