using Folio.App.Library;

namespace Folio.Tests.Library;

public class GlobalGuidanceStoreTests
{
    [Fact]
    public void EnsureDefaults_WritesOnce_AndKeepsUserEdits()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new GlobalGuidanceStore(root);
            store.EnsureDefaults();
            Assert.True(File.Exists(store.InstructionPath));
            Assert.True(File.Exists(store.RulesPath));
            Assert.True(File.Exists(store.MoralPath));

            File.WriteAllText(store.MoralPath, "# Custom moral\n\nKeep this.");
            store.EnsureDefaults();
            Assert.Equal("# Custom moral\n\nKeep this.", File.ReadAllText(store.MoralPath));

            string prompt = store.LoadPromptMarkdown();
            Assert.Contains("Custom moral", prompt);
            Assert.Contains("Global instruction", prompt);
            Assert.Contains("Global rules", prompt);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void DefaultMoral_CitesFuseArticle_AndKeepsHumanChecks()
    {
        string moral = GlobalGuidanceDefaults.Moral;
        Assert.Contains("een-zekering-geen-geweten", moral, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Wiens belang dient dit?", moral);
        Assert.Contains("Whose interest does this serve?", moral);
        Assert.Contains("not a fuse", moral, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("randvoorwaarde", moral, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LibraryInit_CreatesGuidanceFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new LibraryStore(root);
            library.ListProjects();
            Assert.True(Directory.Exists(Path.Combine(root, "guidance")));
            Assert.True(File.Exists(Path.Combine(root, "guidance", "MORAL.md")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
