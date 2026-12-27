using System.Text.Json;
using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

/// <summary>The library and the folder on disk are the same thing, whichever side a change comes from.</summary>
public sealed class LibraryFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Folio-folders-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;

    public LibraryFoldersTests()
    {
        Directory.CreateDirectory(_root);
        _store = new LibraryStore(_root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Disk(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Put(string text, params string[] parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Disk(parts))!);
        File.WriteAllText(Disk(parts), text);
    }

    private LibraryProject Project(string location)
    {
        _store.SyncFolders();
        return _store.ListProjects().Single(p => p.Location == location);
    }

    private string Text(LibraryProject project, string file) =>
        _store.ReadItemMarkdown(project.Id, project.Items.Single(i => i.FileName == file).Id);

    /// <summary>What Explorer shows, with hidden files left out.</summary>
    private string[] Shown() => Directory
        .EnumerateFileSystemEntries(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.Hidden })
        .Select(p => Path.GetRelativePath(_root, p))
        .Where(p => !p.Split('\\')[0].StartsWith('.') && !new[] { "guidance", "memory", "trash", "backups" }.Contains(p.Split('\\')[0]))
        .Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void ChangesInTheApp_AreOnDiskUnderTheSameNames()
    {
        var project = _store.CreateProject("Tesla");
        var item = _store.AddMarkdownItem(project.Id, "Coils: a study", "Coil text.", LibraryItemKind.Note);
        var inner = _store.CreateProjectIn(project.WorkspaceRootPath!, "Patents");
        Assert.Equal(["Tesla", @"Tesla\Coils_ a study.md", @"Tesla\Patents"], Shown());

        _store.RenameItem(project.Id, item.Id, "Coils");
        _store.MoveItem(project.Id, item.Id, inner.Id);
        _store.RenameProject(project.Id, "Nikola Tesla");
        Assert.Equal(["Nikola Tesla", @"Nikola Tesla\Patents", @"Nikola Tesla\Patents\Coils.md"], Shown());
        Assert.Equal("Coil text.", _store.ReadItemMarkdown(inner.Id, item.Id));
        Assert.Equal(@"Nikola Tesla\Patents", _store.GetProject(inner.Id)!.Location);

        _store.UpdateMarkdownItem(inner.Id, item.Id, "Coils", "New coil text.");
        Assert.Equal("New coil text.", File.ReadAllText(Disk("Nikola Tesla", "Patents", "Coils.md")));
        _store.RemoveItem(inner.Id, item.Id);
        Assert.Equal(["Nikola Tesla", @"Nikola Tesla\Patents"], Shown());
    }

    [Fact]
    public void NewFilesAndFolders_AppearInTheApp()
    {
        Put("Loose.", "Loose note.md");
        Put("Deep.", "One", "Two", "Deep.md");
        Put("%PDF", "One", "Paper.pdf");
        Put("x", "One", "Two", "Deep_images", "fig.png");
        _store.SyncFolders();

        Assert.Equal(["", "One", @"One\Two"], _store.ListProjects().Select(p => p.Location).Order());
        Assert.Equal("Loose.", Text(Project(""), "Loose note.md"));
        Assert.Equal("Deep.", Text(Project(@"One\Two"), "Deep.md"));
        Assert.Empty(Project("One").Items);
        Assert.Equal(Disk("One", "Paper.pdf"), Assert.Single(_store.ListUnreadFiles(Project("One"))));
        Assert.False(_store.SyncFolders());

        var tree = LibraryFolderNode.Build(_store, _store.ListProjects());
        var one = Assert.Single(tree.Children);
        Assert.Equal(("One", 1, "Two"), (one.Name, one.DocumentCount, Assert.Single(one.Children).Name));
    }

    [Fact]
    public void EditOnDisk_IsReadInTheApp()
    {
        var project = _store.CreateProject("Notes");
        var item = _store.AddMarkdownItem(project.Id, "Day", "Morning.", LibraryItemKind.Note);
        Put("Evening.", "Notes", "Day.md");
        Assert.True(_store.SyncFolders());
        var after = Assert.Single(Project("Notes").Items);
        Assert.Equal((item.Id, "Evening."), (after.Id, after.Blurb));
        Assert.NotNull(after.ChangedUtc);
        Assert.True(LibraryItemSaver.ChangedSince(_store, new LibraryItemRef(project.Id, item.Id), "Morning."));
    }

    [Fact]
    public void RenameAndMoveOnDisk_KeepTheItemAndWhatFolioKnowsOfIt()
    {
        var one = _store.CreateProject("One");
        var two = _store.CreateProject("Two");
        var item = _store.AddMarkdownItem(one.Id, "Old", "The same words.", LibraryItemKind.Research);
        _store.HideFromMemory(one.Id, item.Id);

        File.Move(Disk("One", "Old.md"), Disk("One", "New.md"));
        var renamed = Assert.Single(Project("One").Items);
        Assert.Equal((item.Id, "New", LibraryItemKind.Research, true), (renamed.Id, renamed.Title, renamed.Kind, renamed.HiddenFromMemory));

        File.Move(Disk("One", "New.md"), Disk("Two", "New.md"));
        Assert.Equal(item.Id, Assert.Single(Project("Two").Items).Id);
        Assert.Empty(Project("One").Items);
    }

    [Fact]
    public void FolderRenamedOnDisk_StaysTheSamePrivateProject()
    {
        var secret = _store.CreateProject("Secret");
        _store.AddMarkdownItem(secret.Id, "A", "Hidden words.", LibraryItemKind.Note);
        _store.SetProjectSharing(secret.Id, ProjectSharing.LocalModelsOnly);
        _store.CreateProject("Archive");

        Directory.Move(Disk("Secret"), Disk("Archive", "Closed"));
        Directory.CreateDirectory(Disk("Archive", "Closed", "Inner"));
        var moved = Project(@"Archive\Closed");
        Assert.Equal((secret.Id, "Closed", ProjectSharing.LocalModelsOnly), (moved.Id, moved.Name, moved.Sharing));
        Assert.Equal("Hidden words.", Text(moved, "A.md"));
        Assert.Equal(ProjectSharing.LocalModelsOnly, Project(@"Archive\Closed\Inner").Sharing);
        Assert.DoesNotContain(_store.ListProjects(), p => p.Location == "Secret");
    }

    [Fact]
    public void CopiedFolder_IsAnotherProject()
    {
        var project = _store.CreateProject("Base");
        var item = _store.AddMarkdownItem(project.Id, "A", "Words.", LibraryItemKind.Note);
        Directory.CreateDirectory(Disk("Base copy"));
        foreach (string file in Directory.GetFiles(Disk("Base")))
        {
            File.Copy(file, Disk("Base copy", Path.GetFileName(file)));
        }

        var copy = Project("Base copy");
        Assert.NotEqual(project.Id, copy.Id);
        Assert.NotEqual(item.Id, Assert.Single(copy.Items).Id);
        Assert.Equal(item.Id, Assert.Single(Project("Base").Items).Id);
    }

    [Fact]
    public void DeletedOnDisk_LeavesTheApp_AndKeepsItsIdWhenItComesBack()
    {
        var project = _store.CreateProject("Notes");
        var item = _store.AddMarkdownItem(project.Id, "Day", "Words.", LibraryItemKind.Note);
        File.Move(Disk("Notes", "Day.md"), _root + ".aside");
        Assert.Empty(Project("Notes").Items);
        Assert.Null(LibraryItemSaver.Resolve(_store, new LibraryItemRef(project.Id, item.Id)));
        File.Move(_root + ".aside", Disk("Notes", "Day.md"));
        Assert.Equal(item.Id, Assert.Single(Project("Notes").Items).Id);

        Directory.Delete(Disk("Notes"), recursive: true);
        _store.SyncFolders();
        Assert.Empty(_store.ListProjects());
        Assert.False(Directory.Exists(Disk("Notes")));
    }

    [Fact]
    public void LinkedDocument_IsAFullFile_ThatFollowsItsSource()
    {
        var one = _store.CreateProject("One");
        var two = _store.CreateProject("Two");
        var source = _store.AddMarkdownItem(one.Id, "Text", "First.", LibraryItemKind.Note);
        var link = _store.AddMarkdownItem(two.Id, "Text", "First.", LibraryItemKind.Note);
        Assert.Equal("First.", File.ReadAllText(Disk("Two", "Text.md")));

        _store.UpdateMarkdownItem(one.Id, source.Id, "Text", "Second.");
        Assert.Equal("Second.", File.ReadAllText(Disk("Two", "Text.md")));
        Put("Third, from Notepad.", "One", "Text.md");
        _store.SyncFolders();
        Assert.Equal("Third, from Notepad.", File.ReadAllText(Disk("Two", "Text.md")));
        Assert.True(_store.GetProject(two.Id)!.Items.Single().IsLink);

        Put("My own version.", "Two", "Text.md");
        _store.SyncFolders();
        Assert.False(_store.GetProject(two.Id)!.Items.Single(i => i.Id == link.Id).IsLink);
        Assert.Equal("Third, from Notepad.", _store.ReadItemMarkdown(one.Id, source.Id));
    }

    [Fact]
    public void Pdf_StaysTheDocument_AndItsTextStaysWithFolio()
    {
        Put("%PDF one", "Papers", "Paper.pdf");
        var project = Project("Papers");
        var item = _store.AddDocument(project.Id, Disk("Papers", "Paper.pdf"), "Read text.").Item;
        Assert.Equal(["Papers", @"Papers\Paper.pdf"], Shown());
        Assert.Equal("Read text.", _store.ReadItemMarkdown(project.Id, item.Id));

        var other = _store.CreateProject("Other");
        File.Move(Disk("Papers", "Paper.pdf"), Disk("Other", "Renamed.pdf"));
        Assert.Equal(item.Id, Assert.Single(Project("Other").Items).Id);
        Assert.Equal("Read text.", _store.ReadItemMarkdown(other.Id, item.Id));

        _store.RemoveItem(other.Id, item.Id);
        Assert.Equal(["Other", "Papers"], Shown());
        _store.RestoreTrash(Assert.Single(_store.ListTrash()).TrashDirectory!);
        Assert.Equal("%PDF one", File.ReadAllText(Disk("Other", "Renamed.pdf")));
        Assert.Equal("Read text.", _store.ReadItemMarkdown(other.Id, item.Id));

        Put("%PDF another document", "Other", "Renamed.pdf");
        Assert.Empty(Project("Other").Items);
        Assert.Single(_store.ListUnreadFiles(Project("Other")));
    }

    [Fact]
    public void OutsideDocument_IsCopiedIn_Once()
    {
        string outside = _root + "-outside.pdf";
        File.WriteAllText(outside, "%PDF x");
        try
        {
            var project = _store.CreateProject("In");
            Assert.False(_store.AddDocument(project.Id, outside, "T").Reused);
            Assert.True(_store.AddDocument(project.Id, outside, "T").Reused);
            Assert.Single(_store.GetProject(project.Id)!.Items);
            Assert.True(File.Exists(outside));
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void DeletedFolder_ComesBackWithItsSubfoldersAndOtherFiles()
    {
        Put("A.", "Top", "A.md");
        Put("B.", "Top", "Sub", "B.md");
        Put("raw", "Top", "data.bin");
        var top = Project("Top");
        string[] before = Shown();
        _store.DeleteProject(top.Id);
        Assert.Empty(Shown());
        Assert.Empty(_store.ListProjects());
        _store.RestoreTrash(Assert.Single(_store.ListTrash()).TrashDirectory!);
        Assert.Equal(before, Shown());
        Assert.Equal("B.", Text(Project(@"Top\Sub"), "B.md"));
        Assert.Equal(top.Id, Project("Top").Id);
    }

    [Fact]
    public void OpenDocument_StopsADelete_WithoutHalfAChange()
    {
        Put("A.", "Top", "A.md");
        var top = Project("Top");
        using (new FileStream(Disk("Top", "A.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => _store.DeleteProject(top.Id));
        }

        Assert.Equal("A.", Text(Project("Top"), "A.md"));
        Assert.Empty(_store.ListTrash());
    }

    [Fact]
    public void LibraryFolderItself_CannotBeDeletedOrRenamed()
    {
        Put("A.", "A.md");
        var root = Project("");
        Assert.Throws<InvalidOperationException>(() => _store.DeleteProject(root.Id));
        Assert.Throws<InvalidOperationException>(() => _store.RenameProject(root.Id, "X"));
        Assert.True(File.Exists(Disk("A.md")));
    }

    [Theory]
    [InlineData("Kant: Perpetual Peace?", "Kant_ Perpetual Peace_")]
    [InlineData("CON", "_CON")]
    [InlineData("..", "Untitled")]
    [InlineData("a/b\\c", "a_b_c")]
    [InlineData("Contents", "Contents")]
    public void Names_AreValidOnWindows(string title, string expected) => Assert.Equal(expected, LibraryStore.SafeName(title));

    [Fact]
    public void OldLibrary_BecomesFolders_AndNoTextIsLost()
    {
        // As Folio stored it before: texts under an id, beside a linked folder that has another name.
        string id = Guid.NewGuid().ToString("N");
        string work = Disk("projects", "New folder");
        Put("Same text.", "projects", "New folder", "Blog draft.md");
        Put("Edited on disk.", "projects", "New folder", "Idea.md");
        Put("Never registered.", "projects", "Loose", "Free.md");
        LibraryItem Item(string itemId, string title, string? hint) => new()
        {
            Id = itemId, Title = title, SourceHint = hint, Kind = LibraryItemKind.Source,
            CreatedUtc = DateTimeOffset.UtcNow.AddDays(-9),
        };
        var project = new LibraryProject
        {
            Id = id,
            Name = "Blog posts",
            WorkspaceRootPath = work,
            Items =
            [
                Item("same", "Blog draft", Path.Combine(work, "Blog draft.md")),
                Item("edited", "Idea", Path.Combine(work, "Idea.md")),
                Item("only", "Kant - Peace: An Essay", null),
            ],
        };
        Put(JsonSerializer.Serialize(project), "projects", id, "project.json");
        Put("Same text.", "projects", id, "files", "same.md");
        Put("Text in Folio.", "projects", id, "files", "edited.md");
        Put("Only in Folio.", "projects", id, "files", "only.md");
        Put(JsonSerializer.Serialize(new LibraryIndex { DedupVersion = 1, ProjectIds = [id] }), "library.json");

        _store.SyncFolders();

        Assert.Equal(
        [
            "projects", @"projects\Loose", @"projects\Loose\Free.md", @"projects\New folder",
            @"projects\New folder\Blog draft.md", @"projects\New folder\Idea (2).md", @"projects\New folder\Idea.md",
            @"projects\New folder\Kant - Peace_ An Essay.md",
        ], Shown());
        var moved = Project(@"projects\New folder");
        Assert.Equal((id, "New folder", "Earlier name in Folio: Blog posts"), (moved.Id, moved.Name, moved.Description));
        Assert.Equal("Same text.", _store.ReadItemMarkdown(id, "same"));
        Assert.Equal("Text in Folio.", _store.ReadItemMarkdown(id, "edited"));
        Assert.Equal("Edited on disk.", Text(moved, "Idea.md"));
        Assert.Equal("Only in Folio.", _store.ReadItemMarkdown(id, "only"));
        string backup = Assert.Single(Directory.GetDirectories(Disk(".folio", "backups")));
        Assert.Equal("Only in Folio.", File.ReadAllText(Path.Combine(backup, "projects", id, "files", "only.md")));
        Assert.False(_store.SyncFolders());
    }

    [Fact]
    public void UnreadableRecord_DoesNotMakeASecondProject()
    {
        var project = _store.CreateProject("Busy");
        _store.AddMarkdownItem(project.Id, "A", "Words.", LibraryItemKind.Note);
        string json = Path.Combine(_store.GetProjectDirectory(project.Id), "project.json");
        using (new FileStream(json, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _store.SyncFolders();
        }

        Assert.Equal(project.Id, Assert.Single(_store.ListProjects()).Id);
        Assert.Single(Project("Busy").Items);
    }
}
