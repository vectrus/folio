using System.Reflection;
using System.Windows;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ui;

public class WindowLoadCoverageTests
{
    [Theory]
    [InlineData(ResearchMode.Research)]
    [InlineData(ResearchMode.GapMap)]
    [InlineData(ResearchMode.PriorArt)]
    [InlineData(ResearchMode.ContradictionHunt)]
    [InlineData(ResearchMode.Transfer)]
    [InlineData(ResearchMode.HypothesisSheet)]
    [InlineData(ResearchMode.Synthesis)]
    public void ResearchModes_Load(ResearchMode mode)
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new ResearchWindow("Invented notes", "# Notes\n\nA short invented document.", _ => { }, mode);
            Assert.Equal(ResearchModeInfo.WindowTitle(mode), window.Title);
            window.Close();
        });
    }

    [Fact]
    public void MainWindow_StartScreenLoads()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new MainWindow();
            window.ShowEmptyState();
            Assert.Equal("Folio", window.Title);
            window.Close();
        });
    }

    [Fact]
    public void RemainingWindowsAndDialogs_Load()
    {
        string root = WpfTestHost.TempFolder("Folio-ui-load-");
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
                Close(new SummarizeWindow("Invented notes", "# Notes\n\nText.", _ => { }));
                Close(new SettingsWindow());
                Close(new LibraryWindow((_, _) => { }));
                Close(new MemoryWindow((_, _) => { }, store));
                Close(new GuidanceWindow());
                Close(new VoiceWindow());
                Close(new DocumentPickDialog("Choose", "Hint", several: true));
                var articles = new ArticleStore(store);
                Close(new PublishArticleDialog(articles, articles.SaveDraft("Canal", "# Canal\n\nText."), "Canal", "# Canal\n\nText."));
                Close(new VoiceWindow("en"));
                Close(new ReadAloudWindow("Invented notes", "# Notes\n\nA short invented text to read aloud."));
                Close(new ConvertDialog("# Notes", "notes.md"));
                Close(new ImportUrlDialog());
                Close(new ImportPostsDialog(articles));
                Close(new CombineDialog());
                Close(new AddTextSourceDialog());
                Close(new SaveToLibraryDialog("Notes", "# Notes", LibraryItemKind.Source));
                Close(new SaveWithLibraryDialog("notes.md", "# Notes"));
                Close(new LibraryAttachDialog(120, 8000));
                Close(new MemorySearchDialog("canal", pickForSession: false));
                Close(new LinkSearchDialog("canal", saveToMemory: false));
                Close(new MemoryListDialog("Hidden items", "Pick one.", [new MemoryListChoice("Canal notes", project.Id)], "Restore"));
                Close(new QuickNotePickDialog(new QuickNoteStore(store)));
                Close(new FolioSkillWindow(new FolioSkillService(AppSettings.Load()), "Notes", "# Notes", null, allowGenerate: false));
                Close(new SelectionAssistWindow("Notes", "# Notes\n\nCanal tolls.", 0, 5, SelectionAssistAction.Edit));
                Close(new MemoryAnalyzeWindow(store, memory, _ => { }, (_, _) => { }, null));
                Close(CreateImportProgress());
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

    private static Window CreateImportProgress()
    {
        var ctor = typeof(ImportProgressWindow).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(string)],
            modifiers: null);
        Assert.NotNull(ctor);
        return (Window)ctor!.Invoke(["Importing notes"]);
    }

    private static void Close(Window window) => window.Close();
}
