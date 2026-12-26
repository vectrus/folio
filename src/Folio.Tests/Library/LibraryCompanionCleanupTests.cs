using System.Text.Json;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class LibraryCompanionCleanupTests
{
    [Fact]
    public void EnsureInitialized_RemovesGeneratedHumanAndAiCopies()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-companions-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Blog posts");
            var original = store.AddMarkdownItem(
                project.Id,
                "Idee, geen AI blogpost",
                "A blog idea about a day without AI.",
                LibraryItemKind.Source);
            var research = store.AddMarkdownItem(
                project.Id,
                "Een dagje geen AI research",
                "# Research notes\n\nFindings about a day without AI.",
                LibraryItemKind.Source);

            WriteCompanions(store, project.Id, original.Id);

            var reopened = new LibraryStore(root);
            reopened.EnsureInitialized();
            var loaded = reopened.GetProject(project.Id)!;

            Assert.Equal(2, loaded.Items.Count);
            Assert.Contains(loaded.Items, i => i.Id == original.Id);
            Assert.Contains(loaded.Items, i => i.Id == research.Id);
            Assert.DoesNotContain(loaded.Items, i => i.IsCompanionCopy);
            Assert.Equal("A blog idea about a day without AI.", reopened.ReadItemMarkdown(project.Id, original.Id));
            Assert.Contains("Findings about a day without AI.", reopened.ReadItemMarkdown(project.Id, research.Id));
            Assert.False(File.Exists(Path.Combine(reopened.GetProjectDirectory(project.Id), "files", "human-copy.md")));
            Assert.False(File.Exists(Path.Combine(reopened.GetProjectDirectory(project.Id), "files", "ai-copy.md")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static void WriteCompanions(LibraryStore store, string projectId, string originalId)
    {
        var project = store.GetProject(projectId)!;
        project.Items.Add(Companion("human-copy", originalId, "Idee, geen AI blogpost (human)", LibraryAudience.Human));
        project.Items.Add(Companion("ai-copy", originalId, "Idee, geen AI blogpost (AI)", LibraryAudience.Ai));
        string dir = Path.Combine(store.GetProjectDirectory(projectId), "files");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "human-copy.md"), "human copy");
        File.WriteAllText(Path.Combine(dir, "ai-copy.md"), "ai copy");
        File.WriteAllText(
            Path.Combine(store.GetProjectDirectory(projectId), "project.json"),
            JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static LibraryItem Companion(string itemId, string originalId, string title, string audience) =>
        new()
        {
            Id = itemId,
            Title = title,
            Kind = LibraryItemKind.Source,
            CreatedUtc = DateTimeOffset.UtcNow,
            DerivedFromItemIds = new List<string> { originalId },
            Audience = audience,
            PairItemId = originalId,
            CharCount = 12,
            Blurb = title,
        };
}
