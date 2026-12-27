using System.Windows;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ui;

public class MilestoneScreenshotTests
{
    [Fact]
    public void CaptureCurrentWindows()
    {
        string? milestone = Environment.GetEnvironmentVariable("FOLIO_SHOT_MILESTONE");
        if (string.IsNullOrWhiteSpace(milestone))
        {
            return;
        }

        string shots = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FolioNight",
            "shots",
            milestone);
        Directory.CreateDirectory(shots);

        string root = WpfTestHost.TempFolder("Folio-ui-now-");
        try
        {
            var store = new LibraryStore(root);
            store.EnsureInitialized();
            var project = store.CreateProject("Workshop");
            store.AddMarkdownItem(project.Id, "Canal notes", "Canal tolls beside the observatory stairs.", LibraryItemKind.Source);
            Seed(store, project.Id);
            var shared = LibraryStore.FromSettings();
            shared.EnsureInitialized();
            Seed(shared, shared.CreateProject("Canal workshop").Id);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);

            WpfTestHost.RunSta(() =>
            {
                Capture(shots, "main-start", () =>
                {
                    var window = new MainWindow();
                    window.ShowEmptyState();
                    return window;
                });
                Capture(shots, "research", () => new ResearchWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { }));
                Capture(shots, "blog", () => new BlogWindow("Invented notes", "# Notes\n\nThe lamp goes on.", _ => { }));
                Capture(shots, "memory", () => new MemoryWindow((_, _) => { }, store));
                Capture(shots, "analyze", () => new MemoryAnalyzeWindow(store, memory, _ => { }, (_, _) => { }, null));
                Capture(shots, "redteam", () => new RedTeamWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { }));
                Capture(shots, "discuss", () => new DiscussWindow(
                    () => new DiscussHostState(
                        new DiscussTabSnapshot("tab1", "Invented notes", "# Notes\n\nCanal tolls.", "Canal tolls."),
                        [new DiscussTabSnapshot("tab1", "Invented notes", "# Notes\n\nCanal tolls.", "Canal tolls.")]),
                    _ => { },
                    (_, _) => { },
                    _ => { }));
                Capture(shots, "summarize", () => new SummarizeWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { }));
                Capture(shots, "library", () => new LibraryWindow((_, _) => { }));
                Capture(shots, "library-selected", () => new LibraryWindow((_, _) => { }),
                    w => ((LibraryWindow)w).ItemList.SelectedIndex = 1);
                Capture(shots, "memory-selected", () => new MemoryWindow((_, _) => { }, store),
                    w => ((MemoryWindow)w).NodeList.SelectedIndex = 3);
                Capture(shots, "memory-analyze", () => new MemoryWindow((_, _) => { }, store), w =>
                {
                    var open = typeof(MemoryWindow).GetMethod("Analyze_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    w.Dispatcher.Invoke(() => { open.Invoke(w, [w, new RoutedEventArgs()]); });
                    WindowScreenshot.Pump(w, TimeSpan.FromSeconds(3));
                });
                Capture(shots, "dialog-save-with-library", () => new SaveWithLibraryDialog("notes.md", "# Notes"));
                Capture(shots, "guidance", () => new GuidanceWindow());
                foreach (string tab in new[] { "Connections", "Models", "Answers", "Limits", "Library and search", "My voice" })
                {
                    Capture(shots, "settings-" + tab.Split((char)32)[0].ToLowerInvariant(), () => new SettingsWindow(),
                        w => ((SettingsWindow)w).SelectTabForTests(tab));
                }

                Capture(shots, "dialog-convert", () => new ConvertDialog("# Notes", "notes.md"));
                Capture(shots, "dialog-save-library", () => new SaveToLibraryDialog("Notes", "# Notes", LibraryItemKind.Source));
                Capture(shots, "dialog-import-url", () => new ImportUrlDialog());
                Capture(shots, "dialog-add-text", () => new AddTextSourceDialog());
                Capture(shots, "dialog-memory-search", () => new MemorySearchDialog("canal", pickForSession: false));
            });
        }
        finally
        {
            GeometricMemoryStore.ResetSnapshotsForTests(root);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void Seed(LibraryStore store, string projectId)
    {
        store.AddMarkdownItem(projectId, "Observatory stairs and the canal tolls of the old harbour district", "Canal tolls paid for the observatory stairs and the lamp.", LibraryItemKind.Research);
        store.AddMarkdownItem(projectId, "Objections to the toll story", "The canal tolls may not explain the observatory lamp.", LibraryItemKind.RedTeam);
        store.AddMarkdownItem(projectId, "The lamp goes on", "A lamp above the canal stairs, lit by toll money.", LibraryItemKind.Blog);
        var other = store.CreateProject("Garden almanac");
        store.AddMarkdownItem(other.Id, "Pruning calendar", "Prune the pear trees in winter, before the sap rises.", LibraryItemKind.Note);
        store.AddMarkdownItem(other.Id, "Soil and lamp heat", "A lamp warms the soil of pear seedlings in winter.", LibraryItemKind.Source);
    }

    private static void Capture(string folder, string name, Func<Window> factory, Action<Window>? prepare = null)
    {
        WindowScreenshot.Capture(factory(), Path.Combine(folder, name + "-100.png"), 1.0, prepare);
        WindowScreenshot.Capture(factory(), Path.Combine(folder, name + "-150.png"), 1.5, prepare);
    }
}
