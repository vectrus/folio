using System.Windows;
using Folio.App;
using Folio.App.Library;
using Folio.Tests.Library;

namespace Folio.Tests.Ui;

public class MemoryDreamPanelTests
{
    private const string Canal =
        "Canal tolls in Delft were recorded beside the observatory stairs. The clerk counted barges at dawn and wrote the names in a ledger. " +
        "Skippers paid with silver coins, grain, or timber when the harbour master agreed. Winter ice closed the lock, so the ledger shows gaps between frost and spring. " +
        "Merchants complained about delays, broken ropes, spoiled cheese, and quarrels over mooring places. The council answered with lanterns, wider quays, trained pilots, and a bell for fog. " +
        "Later historians compared the ledger with church records, weather diaries, tax lists, and letters from families along the river.";

    /// <summary>Set FOLIO_DREAM_SHOTS to a folder to also save pictures of the panel.</summary>
    [Fact]
    public void DreamNow_Suggests_AcceptsAndUndoes_InTheWindow()
    {
        string? shots = Environment.GetEnvironmentVariable("FOLIO_DREAM_SHOTS");
        string pictures = string.IsNullOrWhiteSpace(shots) ? WpfTestHost.TempFolder("Folio-dream-shots-") : shots;
        try
        {
            GeometricMemoryTimeEvalTests.WithRoot(root =>
            {
                var store = new LibraryStore(root);
                var project = store.CreateProject("Workshop");
                store.AddMarkdownItem(project.Id, "Canal notes", Canal, LibraryItemKind.Source);
                store.AddMarkdownItem(project.Id, "Canal notes from the web, saved a second time", Canal + " Saved copy.", LibraryItemKind.Source);
                store.AddMarkdownItem(project.Id, "Blank page", "---\n\n***", LibraryItemKind.Source);
                store.AddMarkdownItem(project.Id, "Rate 2025", "The hourly rate for a workshop is 85 euro and travel is included in the price.", LibraryItemKind.Source);
                store.AddMarkdownItem(project.Id, "Rate 2026", "The hourly rate for a workshop is 110 euro and travel is included in the price.", LibraryItemKind.Source);
                var oldAddress = store.AddMarkdownItem(project.Id, "Office address", "The studio office is in Utrecht, on the Oudegracht. Visitors ring the lower bell.", LibraryItemKind.Note);
                var newAddress = store.AddMarkdownItem(project.Id, "Moving the studio", "The studio office moved to Delft, beside the station.", LibraryItemKind.Note);
                store.SetReplacedBy(project.Id, oldAddress.Id, newAddress.Id);
                store.AddMarkdownItem(project.Id, "Rare zeolite", "Zeolite catalyst pores adsorb hexane in a dry column.", LibraryItemKind.Source);

                WpfTestHost.RunSta(() =>
                {
                    foreach (var (name, width, scale) in new[] { ("dream", 1280.0, 1.0), ("dream-narrow", 960.0, 1.0), ("dream-150", 1280.0, 1.5) })
                    {
                        WindowScreenshot.Capture(
                            new MemoryWindow((_, _) => { }, store) { Width = width, Height = 800 },
                            Path.Combine(pictures, name + ".png"),
                            scale,
                            w => Check((MemoryWindow)w, store));
                    }
                });
            });
        }
        finally
        {
            if (string.IsNullOrWhiteSpace(shots))
            {
                Directory.Delete(pictures, recursive: true);
            }
        }
    }

    private static void Check(MemoryWindow window, LibraryStore store)
    {
        window.Dispatcher.Invoke(window.StartDreamForTests);
        var panel = window.DreamPanelForTests;
        WaitFor(window, () => panel.Lines.Count > 0);
        Assert.True(window.DreamOpenForTests);
        Assert.Equal(Visibility.Visible, panel.Visibility);
        Assert.Equal(3, panel.Report.Suggestions.Count);
        Assert.Empty(store.ListHiddenFromMemory());

        var line = panel.Lines.First(l => l.Suggestion?.Kind == MemoryDreamKind.Empty);
        Finish(window, () => panel.AcceptAsync(line));
        Assert.Single(store.ListHiddenFromMemory());
        Assert.Equal(Visibility.Collapsed, line.ActionsVisibility);

        Finish(window, () => panel.UndoAsync(line));
        Assert.Empty(store.ListHiddenFromMemory());
        Assert.Equal(Visibility.Visible, line.ActionsVisibility);

        window.CloseDreamForTests();
        Assert.Equal(Visibility.Collapsed, panel.Visibility);
        window.Dispatcher.Invoke(window.StartDreamForTests);
        WaitFor(window, () => panel.Lines.Count > 0);

        // Leave one decided line in the picture; the item itself stays in memory.
        panel.Lines.First(l => l.Suggestion?.Kind == MemoryDreamKind.Empty)
            .Decide("Hidden from memory. It is still in your library.", canUndo: true, hidden: true);
        WindowScreenshot.Pump(window, TimeSpan.FromMilliseconds(400));
    }

    private static void Finish(Window window, Func<Task> start)
    {
        // Through the dispatcher, as a click does, so the rest runs on the window thread.
        Task task = window.Dispatcher.Invoke(start);
        WaitFor(window, () => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void WaitFor(Window window, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < until, "The dream panel did not answer in time.");
            WindowScreenshot.Pump(window, TimeSpan.FromMilliseconds(50));
        }
    }
}
