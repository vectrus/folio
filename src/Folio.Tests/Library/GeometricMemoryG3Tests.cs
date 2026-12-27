using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG3Tests
{
    [Fact]
    public void HiddenItem_StaysHiddenAfterRebuild_AndStillOpensFromProject()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Notes");
            var item = store.AddMarkdownItem(
                project.Id,
                "Hidden battery",
                "Lithium iron phosphate thermal stability.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(project.Id, "Keep", "sourdough starter flour water", LibraryItemKind.Source);

            store.HideFromMemory(project.Id, item.Id);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.Rebuild(store);
            Assert.DoesNotContain(memory.Load().Nodes, n => n.ItemId == item.Id);
            Assert.Contains("Lithium iron phosphate", store.ReadItemMarkdown(project.Id, item.Id));

            GeometricMemoryStore.ResetSnapshotsForTests(root);
            var restarted = GeometricMemoryStore.ForLibrary(store);
            restarted.EnsureCurrent(store);
            Assert.DoesNotContain(restarted.Load().Nodes, n => n.ItemId == item.Id);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void HiddenAndDeletedItems_DoNotAppearInQuery()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Mix");
            var hidden = store.AddMarkdownItem(
                project.Id,
                "Hidden LFP",
                "Lithium iron phosphate thermal stability uniquehidden.",
                LibraryItemKind.Source);
            var deleted = store.AddMarkdownItem(
                project.Id,
                "Deleted LFP",
                "Lithium iron phosphate cycle life uniquedeleted.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Visible pack",
                "Lithium iron phosphate pack design thermal stability.",
                LibraryItemKind.Source);

            store.HideFromMemory(project.Id, hidden.Id);
            store.RemoveItem(project.Id, deleted.Id);

            var memory = GeometricMemoryStore.ForLibrary(store);
            var query = memory.Query(store, "lithium iron phosphate thermal stability", maxCharacters: 8_000);
            Assert.DoesNotContain(query.Hits, h => h.Node.ItemId == hidden.Id);
            Assert.DoesNotContain(query.Hits, h => h.Node.ItemId == deleted.Id);
            Assert.DoesNotContain(query.Markdown, "uniquehidden", StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(File.ReadAllText(memory.BriefPath), "Hidden LFP");
            Assert.DoesNotContain(File.ReadAllText(memory.BriefPath), "Deleted LFP");
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void DeleteThenRestore_ReturnsSameTextImagesAndId()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Trash");
            var item = store.AddMarkdownItem(
                project.Id,
                "Illustrated",
                "Canal notes with a figure.",
                LibraryItemKind.Source);
            string imageDir = Path.Combine(root, "projects", project.Id, "files", item.Id + "_images");
            Directory.CreateDirectory(imageDir);
            File.WriteAllText(Path.Combine(imageDir, "fig.txt"), "figure-bytes");

            store.RemoveItem(project.Id, item.Id);
            Assert.Empty(store.GetProject(project.Id)!.Items);
            var trash = Assert.Single(store.ListTrash());
            var restored = store.RestoreTrash(trash.TrashDirectory!);
            Assert.Equal(item.Id, restored.Id);
            Assert.Equal("Canal notes with a figure.", store.ReadItemMarkdown(project.Id, restored.Id));
            Assert.Equal("figure-bytes", File.ReadAllText(Path.Combine(imageDir, "fig.txt")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void RemoveHere_KeepsLinkedProjectText()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var alpha = store.CreateProject("Alpha");
            var beta = store.CreateProject("Beta");
            const string body = "Shared canal maintenance notes for the dikes.";
            var canonical = store.AddMarkdownItem(alpha.Id, "Canal", body, LibraryItemKind.Source);
            store.AddMarkdownItem(beta.Id, "Canal", body, LibraryItemKind.Source);
            Assert.Contains(store.GetProject(beta.Id)!.Items, i => i.IsLink);

            store.RemoveItem(alpha.Id, canonical.Id, removeEverywhere: false);
            Assert.DoesNotContain(store.GetProject(alpha.Id)!.Items, i => i.Id == canonical.Id);
            var kept = store.GetProject(beta.Id)!.Items.Single();
            Assert.False(kept.IsLink);
            Assert.Equal(body, store.ReadItemMarkdown(beta.Id, kept.Id));
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            Assert.Contains(memory.Load().Nodes, n => n.ItemId == kept.Id);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void TrashWriteFailure_DeletesNothing()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Safe");
            var item = store.AddMarkdownItem(project.Id, "Keep me", "unique trash failure body", LibraryItemKind.Source);
            string trashRoot = Path.Combine(root, "trash");
            File.WriteAllText(trashRoot, "not a directory");

            Assert.ThrowsAny<Exception>(() => store.RemoveItem(project.Id, item.Id));
            Assert.Single(store.GetProject(project.Id)!.Items);
            Assert.Equal("unique trash failure body", store.ReadItemMarkdown(project.Id, item.Id));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ExplicitMemorySave_RestoresHiddenItem_AutomaticSaveDoesNot()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var memoryLibrary = new MemoryLibraryStore(store);
            const string body = "Whitehead process becoming actual occasions.";
            var item = memoryLibrary.Save("Process", body, LibraryItemKind.Source, "hint-process");
            store.HideFromMemory(memoryLibrary.FindProject()!.Id, item.Id);

            var automatic = memoryLibrary.Save("Process", body, LibraryItemKind.Source, "hint-process", restoreHidden: false);
            Assert.True(store.GetProject(memoryLibrary.FindProject()!.Id)!.Items.Single(i => i.Id == automatic.Id).HiddenFromMemory);

            var explicitSave = memoryLibrary.Save("Process", body, LibraryItemKind.Source, "hint-process");
            Assert.False(store.GetProject(memoryLibrary.FindProject()!.Id)!.Items.Single(i => i.Id == explicitSave.Id).HiddenFromMemory);
            Assert.True(memoryLibrary.LastSaveRestoredHidden);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void RestoreTrash_WhenOriginalProjectIsGone_UsesMemoryProject()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Gone");
            var item = store.AddMarkdownItem(project.Id, "Canal", "Restored canal notes.", LibraryItemKind.Source);
            store.RemoveItem(project.Id, item.Id);
            store.DeleteProject(project.Id);

            var trash = Assert.Single(store.ListTrash(), t => !t.IsProject);
            var restored = store.RestoreTrash(trash.TrashDirectory!);
            Assert.Equal(item.Id, restored.Id);
            var memoryProject = new MemoryLibraryStore(store).FindProject();
            Assert.NotNull(memoryProject);
            Assert.Contains(memoryProject!.Items, i => i.Id == item.Id);
            Assert.Equal("Restored canal notes.", store.ReadItemMarkdown(memoryProject.Id, restored.Id));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void HiddenAndDeletedItems_StayOutOfPromptMarkdown()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Prompt");
            var hidden = store.AddMarkdownItem(
                project.Id,
                "Hidden prompt source",
                "UniquePromptHiddenToken thermal pack notes.",
                LibraryItemKind.Source);
            var deleted = store.AddMarkdownItem(
                project.Id,
                "Deleted prompt source",
                "UniquePromptDeletedToken thermal pack notes.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Visible pack",
                "Lithium iron phosphate pack design thermal stability.",
                LibraryItemKind.Source);
            store.HideFromMemory(project.Id, hidden.Id);
            store.RemoveItem(project.Id, deleted.Id);

            var query = GeometricMemoryStore.ForLibrary(store).Query(
                store,
                "lithium iron phosphate thermal pack",
                maxCharacters: 8_000);
            Assert.DoesNotContain("UniquePromptHiddenToken", query.Markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UniquePromptDeletedToken", query.Markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Hidden prompt source", query.Markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Deleted prompt source", query.Markdown, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-mem-g3-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        GeometricMemoryStore.ResetSnapshotsForTests(root);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
