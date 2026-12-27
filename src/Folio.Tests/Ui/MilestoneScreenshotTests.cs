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
                Capture(shots, "guidance", () => new GuidanceWindow());
                Capture(shots, "settings", () => new SettingsWindow());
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

    private static void Capture(string folder, string name, Func<Window> factory)
    {
        WindowScreenshot.Capture(factory(), Path.Combine(folder, name + "-100.png"), 1.0);
        WindowScreenshot.Capture(factory(), Path.Combine(folder, name + "-150.png"), 1.5);
    }
}
