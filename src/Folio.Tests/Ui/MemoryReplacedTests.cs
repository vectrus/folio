using Folio.App;
using Folio.App.Library;
using Folio.Tests.Library;

namespace Folio.Tests.Ui;

public class MemoryReplacedTests
{
    /// <summary>Set FOLIO_DREAM_SHOTS to a folder to also save pictures.</summary>
    [Fact]
    public void Details_ShowDates_AndMarkingWorks()
    {
        string? shots = Environment.GetEnvironmentVariable("FOLIO_DREAM_SHOTS");
        string pictures = string.IsNullOrWhiteSpace(shots) ? WpfTestHost.TempFolder("Folio-replaced-shots-") : shots;
        try
        {
            GeometricMemoryTimeEvalTests.WithRoot(root =>
            {
                var store = GeometricMemoryTimeEvalSet.BuildTimeLibrary(root);
                WpfTestHost.RunSta(() =>
                {
                    IReadOnlyList<MemoryListChoice> choices = [];
                    WindowScreenshot.Capture(
                        new MemoryWindow((_, _) => { }, store) { Width = 1280, Height = 800 },
                        Path.Combine(pictures, "replaced.png"),
                        1.0,
                        w =>
                        {
                            var window = (MemoryWindow)w;
                            var nodes = window.NodeList.Items.OfType<GeometricMemoryNode>().ToList();
                            var old = nodes.Single(n => n.Title == "Hourly rate");
                            var newer = nodes.Single(n => n.Title == "Rates for this year");
                            window.NodeList.SelectedItem = old;
                            Assert.Equal("Added 2024-01-08.", window.DetailDateForTests);

                            choices = window.ReplacementChoicesForTests(old);
                            Assert.StartsWith("Rates for this year", choices[0].Label, StringComparison.Ordinal);

                            var task = window.Dispatcher.Invoke(() => window.SetReplacedByForTests(old, newer));
                            for (int i = 0; i < 400 && !task.IsCompleted; i++)
                            {
                                WindowScreenshot.Pump(window, TimeSpan.FromMilliseconds(50));
                            }

                            task.GetAwaiter().GetResult();
                            Assert.Equal("Added 2024-01-08. Replaced by \"Rates for this year\".", window.DetailDateForTests);
                        });
                    WindowScreenshot.Capture(
                        new MemoryListDialog(
                            "Replaced by a newer item",
                            "Which item replaces \"Hourly rate\"? Research and Blog then get the newer one first. Nothing is hidden or deleted.",
                            choices,
                            "Mark as replaced",
                            "No longer replaced"),
                        Path.Combine(pictures, "replaced-dialog.png"));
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
}
