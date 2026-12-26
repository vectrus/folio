using System.Collections.Concurrent;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class LibraryStoreTests
{
    [Fact]
    public void CreateProject_AddItem_RoundTrips()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Alpha");
            Assert.False(string.IsNullOrWhiteSpace(project.Id));

            var item = store.AddMarkdownItem(
                project.Id,
                "Notes",
                "# Hello\n\nWorld",
                LibraryItemKind.Source,
                sourceHint: "demo.md");

            var loaded = store.GetProject(project.Id);
            Assert.NotNull(loaded);
            Assert.Single(loaded!.Items);
            Assert.Equal(item.Id, loaded.Items[0].Id);
            Assert.Equal("# Hello\n\nWorld", store.ReadItemMarkdown(project.Id, item.Id));
            Assert.False(string.IsNullOrWhiteSpace(loaded.Items[0].Blurb));
            Assert.True(File.Exists(Path.Combine(store.GetProjectDirectory(project.Id), "agent.json")));

            store.UpdateMarkdownItem(project.Id, item.Id, "Notes revised", "# Hello\n\nAgain");
            Assert.Equal("# Hello\n\nAgain", store.ReadItemMarkdown(project.Id, item.Id));
            Assert.Equal("Notes revised", store.GetProject(project.Id)!.Items[0].Title);

            var listed = store.ListProjects();
            Assert.Contains(listed, p => p.Id == project.Id);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void RenameAndDeleteProject_Works()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Temp");
            store.RenameProject(project.Id, "Renamed");
            Assert.Equal("Renamed", store.GetProject(project.Id)!.Name);

            store.DeleteProject(project.Id);
            Assert.Null(store.GetProject(project.Id));
            Assert.Empty(store.ListProjects());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void LinkedWorkspace_WritesAgentJsonAndProjectLink()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-lib-" + Guid.NewGuid().ToString("N"));
        string workspace = Path.Combine(Path.GetTempPath(), "Folio-ws-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("DocsTopic", workspaceRootPath: workspace);
            Assert.Equal(Path.GetFullPath(workspace), project.WorkspaceRootPath);
            Assert.True(Directory.Exists(workspace));
            Assert.True(File.Exists(Path.Combine(workspace, "agent.json")));
            Assert.True(File.Exists(Path.Combine(workspace, "folio-project.json")));

            var (item, path) = store.SaveMarkdownToProjectWorkspace(
                project.Id,
                "notes.md",
                "# From workspace\n\nbody",
                LibraryItemKind.Source);

            Assert.True(File.Exists(path));
            Assert.StartsWith(Path.GetFullPath(workspace), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(path, item.SourceHint);
            Assert.Contains(store.GetProject(project.Id)!.Items, i => i.Id == item.Id);
            Assert.True(File.Exists(Path.Combine(workspace, "provenance.jsonl")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            if (Directory.Exists(workspace))
            {
                Directory.Delete(workspace, recursive: true);
            }
        }
    }

    [Fact]
    public void Provenance_TracksDerivedFrom()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Chain");
            var source = store.AddMarkdownItem(project.Id, "Src", "source body", LibraryItemKind.Source);
            var research = store.AddMarkdownItem(
                project.Id,
                "Research",
                "research body",
                LibraryItemKind.Research,
                derivedFromItemIds: new[] { source.Id },
                createdBy: LibraryCreatedBy.Research);

            Assert.Equal(new[] { source.Id }, research.DerivedFromItemIds);
            var manifest = store.GetAgentManifest(project.Id);
            Assert.NotNull(manifest);
            Assert.Contains(manifest!.Items, i => i.Id == research.Id && i.From.Contains(source.Id));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ConcurrentCreateProject_FromTwoStoreInstances_DoesNotDropIndexEntries()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storeA = new LibraryStore(root);
            var storeB = new LibraryStore(root);
            const int perStore = 25;
            var createdIds = new ConcurrentBag<string>();

            Parallel.Invoke(
                () =>
                {
                    for (int i = 0; i < perStore; i++)
                    {
                        createdIds.Add(storeA.CreateProject($"A-{i}").Id);
                    }
                },
                () =>
                {
                    for (int i = 0; i < perStore; i++)
                    {
                        createdIds.Add(storeB.CreateProject($"B-{i}").Id);
                    }
                });

            var listed = storeA.ListProjects();
            Assert.Equal(perStore * 2, createdIds.Distinct().Count());
            Assert.Equal(perStore * 2, listed.Count);
            foreach (string id in createdIds)
            {
                Assert.Contains(listed, p => p.Id == id);
            }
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
