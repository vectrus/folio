using System.Windows;
using Folio.App.Library;

namespace Folio.App;

public partial class MemoryAnalyzeWindow : Window
{
    internal MemoryAnalyzeWindow(
        LibraryStore store,
        GeometricMemoryStore memory,
        Action<IReadOnlyList<string>> selectNodes,
        Action<string, string?> openMarkdown,
        Action<IReadOnlyList<SessionSource>>? addToSession)
    {
        InitializeComponent();
        AnalyzePanel.Attach(store, memory, selectNodes, openMarkdown, addToSession, this);
        AnalyzePanel.CloseRequested += (_, _) => Close();
        Loaded += async (_, _) => await AnalyzePanel.ReloadAsync();
    }

    internal GeometricMemoryAnalysisReport Report => AnalyzePanel.Report;
}
