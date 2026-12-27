using System.Text;
using System.Windows;

namespace Folio.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // One-way MDReader → Folio AppData copy (never deletes legacy data).
        LegacyDataMigrator.MigrateIfNeeded();

        _ = AppSettings.Load();
        string? settingsWarning = AppSettings.ConsumeLoadWarning();
        if (!string.IsNullOrWhiteSpace(settingsWarning))
        {
            MessageBox.Show(
                settingsWarning,
                "Folio settings",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        // Needed so Encoding.GetEncoding(1252) (legacy Windows-1252 fallback
        // for markdown files without a BOM that aren't valid UTF-8) resolves
        // - .NET no longer ships legacy code pages built in.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                CrashLog.Write("AppDomain.UnhandledException (fatal)", ex);
            }
        };

        var args = (e.Args ?? Array.Empty<string>())
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .ToArray();

        // Opening a second file (e.g. double-clicking another .md in
        // Explorer) should add a tab to the already-running window rather
        // than spawn a second one - if an existing instance picks this up,
        // this process has nothing left to do.
        if (!SingleInstance.TryAcquire(args))
        {
            Shutdown();
            return;
        }

        Help.HelpWindow.RegisterF1();
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();

        OpenRequested(mainWindow, args);

        mainWindow.OfferRecovery();

        // No file argument (e.g. Start Menu): empty state with New / Open.
        if (mainWindow.TabCount == 0)
        {
            mainWindow.ShowEmptyState();
        }

        SingleInstance.StartListening(paths => Dispatcher.Invoke(() =>
        {
            if (mainWindow.WindowState == WindowState.Minimized)
            {
                mainWindow.WindowState = WindowState.Normal;
            }

            mainWindow.Activate();
            OpenRequested(mainWindow, paths);
        }));
    }

    /// <summary>The installer starts Folio with this to show which extra programs are installed.</summary>
    internal const string SetupCheckArgument = "--setup-check";

    private static void OpenRequested(MainWindow window, IEnumerable<string> args)
    {
        foreach (string arg in args)
        {
            if (string.Equals(arg, SetupCheckArgument, StringComparison.OrdinalIgnoreCase))
            {
                window.ShowHelp(Help.HelpContent.SetupId);
            }
            else
            {
                window.OpenFileInNewTab(arg);
            }
        }
    }

    // Last-resort safety net: a single bad click (e.g. a markdown link whose
    // path resolution throws) should never take down every open tab. Any
    // exception that escapes a UI event handler ends up here instead of
    // crashing the process.
    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog.Write("DispatcherUnhandledException", e.Exception);

        MessageBox.Show(
            $"Folio ran into a problem but will stay open:\n\n{e.Exception.Message}",
            "Folio",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
