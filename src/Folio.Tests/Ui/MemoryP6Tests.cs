using System.Windows;
using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Ui;

public class MemoryP6Tests
{
    [Fact]
    public void ClearHighlightMessage_IsAcceptedWithoutANodeId()
    {
        var index = new GeometricMemoryIndex
        {
            Nodes = { new GeometricMemoryNode { Id = "p/i", Title = "Safe" } },
        };
        Assert.True(MemoryMapPayload.TryReadEvent("""{"type":"clearHighlight"}""", index, out var parsed));
        Assert.Equal("clearHighlight", parsed.Type);
        string page = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "Assets", "memory-map", "map.js"));
        Assert.Contains("clearHighlight", page, StringComparison.Ordinal);
        Assert.Contains("Showing ", page, StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzePanel_HasTheThreeActions()
    {
        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MemoryAnalyzePanel.xaml"));
        Assert.Contains("Discuss this theme", xaml, StringComparison.Ordinal);
        Assert.Contains("Add to session", xaml, StringComparison.Ordinal);
        Assert.Contains("Hide this one", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_TakesMostOfTheWindow_AndAddToSessionFollowsTheCaller()
    {
        string root = WpfTestHost.TempFolder("Folio-mem-p6-");
        try
        {
            var store = new LibraryStore(root);
            store.EnsureInitialized();
            var project = store.CreateProject("Workshop");
            store.AddMarkdownItem(project.Id, "Canal notes", "Canal tolls beside the observatory stairs.", LibraryItemKind.Source);
            store.AddMarkdownItem(project.Id, "Lock notes", "Canal lock gates and water stairs.", LibraryItemKind.Source);

            WpfTestHost.RunSta(() =>
            {
                var fromMain = new MemoryWindow((_, _) => { }, store)
                {
                    Width = 1280,
                    Height = 800,
                };
                fromMain.Show();
                WaitForMap(fromMain);
                Assert.False(fromMain.AddToSessionVisibleForTests);
                double coverage = fromMain.MapCoverageForTests();
                Assert.True(
                    coverage >= 0.40,
                    $"Map should cover at least 40% with no selection. Coverage was {coverage:0.00}. {fromMain.MapCoverageDebugForTests()}");
                fromMain.Close();

                var fromResearch = new MemoryWindow((_, _) => { }, store, _ => { });
                fromResearch.Show();
                Assert.True(fromResearch.AddToSessionVisibleForTests);
                fromResearch.Close();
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

    [Fact]
    public void Hide_DoesNotDelete_AndDeleteStillAsks()
    {
        string source = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MemoryWindow.xaml.cs"));
        Assert.Contains("HideFromMemory", source, StringComparison.Ordinal);
        Assert.Contains("MessageBoxButton.YesNo", source, StringComparison.Ordinal);
        Assert.Contains("Delete", source, StringComparison.Ordinal);
        string analyze = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MemoryAnalyzePanel.xaml.cs"));
        Assert.Contains("HideFromMemory", analyze, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveItem", analyze, StringComparison.Ordinal);
    }

    private static void WaitForMap(MemoryWindow window)
    {
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(20))
        {
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            if (window.NodeCountForTests > 0 &&
                window.MapSurfaceForTests.Visibility == Visibility.Visible &&
                window.MapCoverageForTests() >= 0.40)
            {
                return;
            }

            Thread.Sleep(50);
        }
    }
}
