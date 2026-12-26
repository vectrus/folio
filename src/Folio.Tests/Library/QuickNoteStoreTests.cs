using Folio.App.Library;

namespace Folio.Tests.Library;

public class QuickNoteStoreTests
{
    [Fact]
    public void Save_CreatesArticleIdeasProjectAndNote()
    {
        string root = NewRoot();
        try
        {
            var notes = new QuickNoteStore(new LibraryStore(root));
            var saved = notes.Save("Workbench lamp", "The lamp goes on. Causes cascade.");

            Assert.Equal("Workbench lamp", saved.Title);
            Assert.Equal(LibraryItemKind.Note, saved.Item.Kind);
            Assert.Equal(LibraryCreatedBy.QuickNote, saved.Item.CreatedBy);

            var project = notes.FindProject();
            Assert.NotNull(project);
            Assert.Equal(QuickNoteStore.ProjectRole, project!.Role);
            Assert.Equal(QuickNoteStore.DefaultProjectName, project.Name);
            Assert.Single(notes.ListNotes());
            Assert.Equal("The lamp goes on. Causes cascade.", notes.ListNotes()[0].Body);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Save_DerivesTitleFromFirstLine_AndRefusesEmptyBody()
    {
        string root = NewRoot();
        try
        {
            var notes = new QuickNoteStore(new LibraryStore(root));
            Assert.Equal(QuickNoteStore.EmptyNoteRefusal, QuickNoteStore.RefuseIfEmpty("  "));
            Assert.Throws<InvalidOperationException>(() => notes.Save("Title", "  "));

            var saved = notes.Save("  ", "# Stay humble after a model helps\n\nAsk for the example.");
            Assert.Equal("Stay humble after a model helps", saved.Title);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Save_UpdatesExistingNoteWithoutDuplicatingProject()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var notes = new QuickNoteStore(store);
            var first = notes.Save("Idea", "First wording.");
            var updated = notes.Save("Idea revised", "Second wording.", first.ItemId);

            Assert.Equal(first.ItemId, updated.ItemId);
            Assert.Equal("Idea revised", updated.Title);
            Assert.Equal("Second wording.", store.ReadItemMarkdown(updated.ProjectId, updated.ItemId));
            Assert.Single(notes.ListNotes());
            Assert.Single(store.ListProjects());
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void EnsureProject_ReusesNamedInboxAndStampsRole()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var existing = store.CreateProject(QuickNoteStore.DefaultProjectName);
            Assert.True(string.IsNullOrWhiteSpace(existing.Role));

            var notes = new QuickNoteStore(store);
            var project = notes.EnsureProject();
            Assert.Equal(existing.Id, project.Id);
            Assert.Equal(QuickNoteStore.ProjectRole, store.GetProject(existing.Id)!.Role);
            Assert.Single(store.ListProjects());
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Delete_RemovesNoteAndKeepsProject()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var notes = new QuickNoteStore(store);
            var saved = notes.Save("Temp idea", "Throwaway.");
            notes.Delete(saved.ItemId);

            Assert.Empty(notes.ListNotes());
            Assert.NotNull(store.GetProject(saved.ProjectId));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void ListNotes_DoesNotCreateProject()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var notes = new QuickNoteStore(store);
            Assert.Empty(notes.ListNotes());
            Assert.Empty(store.ListProjects());
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-notes-" + Guid.NewGuid().ToString("N"));

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
