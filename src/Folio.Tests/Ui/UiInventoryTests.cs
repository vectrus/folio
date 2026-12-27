using Folio.App;

namespace Folio.Tests.Ui;

public class UiInventoryTests
{
    [Fact]
    public void Tests_DoNotUseTheRealSettingsFolder()
    {
        string real = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Folio");
        Assert.False(
            string.Equals(AppSettings.SettingsDirectory, real, StringComparison.OrdinalIgnoreCase),
            "Tests must use the settings override.");
        Assert.StartsWith(Path.GetTempPath().TrimEnd('\\'), AppSettings.SettingsDirectory, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EveryBaselineNameAndHandlerStillExists()
    {
        string app = UiInventory.FindAppDirectory();
        var baseline = UiInventory.LoadBaseline();
        var names = UiInventory.CollectNames(app);
        var handlers = UiInventory.CollectHandlers(app);

        var requiredNames = baseline.Windows.SelectMany(w => w.Names).Distinct(StringComparer.Ordinal);
        var requiredHandlers = baseline.Windows.SelectMany(w => w.Handlers).Distinct(StringComparer.Ordinal);
        var missingNames = UiInventory.Missing(requiredNames, names);
        var missingHandlers = UiInventory.Missing(requiredHandlers, handlers);

        Assert.True(missingNames.Count == 0, "Missing names: " + string.Join(", ", missingNames));
        Assert.True(missingHandlers.Count == 0, "Missing handlers: " + string.Join(", ", missingHandlers));
    }

    [Fact]
    public void MainWindow_KeepsEveryMenuAndButtonHandler()
    {
        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MainWindow.xaml"));
        var clicks = UiInventory.CollectMainWindowClicks(xaml);
        string[] required =
        [
            "NewMenuItem_Click", "QuickNoteMenuItem_Click", "OpenMenuItem_Click", "ImportMenuItem_Click",
            "ImportUrlMenuItem_Click", "SaveMenuItem_Click", "SaveAsMenuItem_Click", "CloseTabMenuItem_Click",
            "ExitMenuItem_Click", "AiEditSelectionMenuItem_Click", "AiResearchSelectionMenuItem_Click",
            "AiRedTeamSelectionMenuItem_Click", "SettingsMenuItem_Click", "ResearchMenuItem_Click",
            "ContinueResearchMenuItem_Click", "RedTeamMenuItem_Click", "GapMapMenuItem_Click",
            "PriorArtMenuItem_Click", "ContradictionMenuItem_Click", "TransferMenuItem_Click",
            "HypothesisMenuItem_Click", "SynthesisMenuItem_Click", "SummarizeMenuItem_Click",
            "DiscussMenuItem_Click", "BlogMenuItem_Click", "LibraryMenuItem_Click", "MemoryMenuItem_Click",
            "GuidanceMenuItem_Click", "AddToProjectMenuItem_Click", "CombineMenuItem_Click",
            "ConvertMenuItem_Click",
        ];
        var missing = UiInventory.Missing(required, clicks);
        Assert.True(missing.Count == 0, "Missing main-window handlers: " + string.Join(", ", missing));
    }

    [Fact]
    public void RemovingOneHandler_MakesTheInventoryCheckFail()
    {
        string app = UiInventory.FindAppDirectory();
        var handlers = UiInventory.CollectHandlers(app);
        handlers.Remove("Save_Click");
        var baseline = UiInventory.LoadBaseline();
        var required = baseline.Windows.SelectMany(w => w.Handlers).Distinct(StringComparer.Ordinal);
        var missing = UiInventory.Missing(required, handlers);
        Assert.Contains("Save_Click", missing);
    }

    [Fact]
    public void MainWindow_UsesComponentPackAddresses()
    {
        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MainWindow.xaml"));
        Assert.DoesNotContain("pack://application:,,,/app.ico", xaml, StringComparison.Ordinal);
        Assert.Contains("/Folio;component/app.ico", xaml, StringComparison.Ordinal);
        Assert.Contains("/Folio;component/Assets/folio-mark.png", xaml, StringComparison.Ordinal);
    }
}
