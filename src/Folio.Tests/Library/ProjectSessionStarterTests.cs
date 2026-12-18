using Folio.App.Library;

namespace Folio.Tests.Library;

public class ProjectSessionStarterTests
{
    [Fact]
    public void Build_PreferLatestResearch_ForContinueResearch()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-seed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Topic", workspaceRootPath: Path.Combine(root, "ws"));
            store.AddMarkdownItem(project.Id, "Doc", "source text", LibraryItemKind.Source);
            var research = store.AddMarkdownItem(
                project.Id,
                "Notes",
                "prior research findings",
                LibraryItemKind.Research);

            var seed = ProjectSessionStarter.Build(store, project.Id, "continue-research");
            Assert.Contains("prior research findings", seed.DocumentMarkdown);
            Assert.Contains(research.Id, seed.DerivedFromItemIds);
            Assert.Equal(project.Id, seed.ProjectId);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
