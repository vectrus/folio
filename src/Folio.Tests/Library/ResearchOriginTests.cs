using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Library;

public sealed class ResearchOriginTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Folio-origin-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;

    public ResearchOriginTests() => _store = new LibraryStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string Notes(string? id, string extra = "") =>
        "# Research notes: Untitled\n\n- Model A: x\n" + (id is null ? "" : ResearchOriginStore.FormatLine(id) + "\n") + extra + "\n## A\n\nText.\n";

    [Fact]
    public void Notes_CarryTheSessionId_AndFindEverythingBack()
    {
        string id = ResearchOriginStore.NewId();
        var service = new ResearchService(new AppSettings(), "Untitled", "My plan.", originId: id);
        string notes = service.BuildNotesMarkdown();
        Assert.Equal(id, ResearchOriginStore.FindId(notes));
        Assert.Equal(id, ResearchOriginStore.FindId(notes.Replace("\r\n", "\n")));

        new ResearchOriginStore(_store).Keep(
            id,
            new SessionSource("Untitled", SessionSourceKind.Text, "My plan."),
            [new SessionSource("Letter 18", SessionSourceKind.Url, "Set aside some days.", "https://example.com/18")],
            [new WebSearchHit("Study", "https://example.com/study", "About skill.", "web")]);

        RecoveredSources found = ResearchSourceFinder.Find(_store, notes + "\nedited by hand");
        Assert.Equal(["My plan.", "Set aside some days."], found.Sources.Select(s => s.Markdown));
        Assert.Equal("https://example.com/18", found.Sources[1].Url);
        Assert.Equal("Study", Assert.Single(found.Links).Title);
        Assert.Contains("2 sources and 1 link", found.Message);
    }

    [Fact]
    public void LibraryItems_AreKeptAsReferences_AndPrivateTextStaysInItsProject()
    {
        var open = _store.CreateProject("Open");
        var closed = _store.CreateProject("Closed");
        LibraryItem shared = _store.AddMarkdownItem(open.Id, "Shared book", "Shared words.", LibraryItemKind.Source);
        LibraryItem secret = _store.AddMarkdownItem(closed.Id, "Secret title", "Secret words.", LibraryItemKind.Source);
        _store.SetProjectSharing(closed.Id, ProjectSharing.LocalModelsOnly);
        string id = ResearchOriginStore.NewId();
        SessionSource Source(string project, LibraryItem item, string text, bool local) =>
            new(item.Title, SessionSourceKind.Library, text, libraryProjectId: project, libraryItemId: item.Id, localOnly: local);
        new ResearchOriginStore(_store).Keep(
            id, null, [Source(open.Id, shared, "Shared words.", false), Source(closed.Id, secret, "Secret words, edited.", true)], []);

        string file = File.ReadAllText(Path.Combine(_root, ResearchOriginStore.FolderName, id + ".json"));
        Assert.DoesNotContain("Secret", file);
        Assert.DoesNotContain("Shared words", file);

        RecoveredSources found = ResearchSourceFinder.Find(_store, Notes(id));
        Assert.Equal([false, true], found.Sources.Select(s => s.LocalOnly));

        _store.UpdateMarkdownItem(open.Id, shared.Id, "Shared book", "Other words.");
        _store.RemoveItem(closed.Id, secret.Id);
        found = ResearchSourceFinder.Find(_store, Notes(id));
        Assert.Equal("Other words.", Assert.Single(found.Sources).Markdown);
        Assert.Contains("1 source can no longer be found", found.Message);
        Assert.Contains("1 source changed", found.Message);
    }

    [Fact]
    public void OlderSavedNotes_UseTheDossier_AndNothingThatOnlyLooksRelated()
    {
        var project = _store.CreateProject("Dag zonder AI");
        _store.AddMarkdownItem(project.Id, "Unrelated in the same project", "Something else.", LibraryItemKind.Source);
        var dossier = ResearchDossierStore.Save(
            _store, project.Id, "Untitled", "My plan about Unrelated in the same project.", Notes(null),
            [new SessionSource("Letter 18", SessionSourceKind.Text, "Set aside some days.")],
            [new WebSearchHit("Study", "https://example.com/study", "", "web")],
            "Research");

        RecoveredSources found = ResearchSourceFinder.Find(
            _store, Notes(null) + "unsaved edit", new LibraryItemRef(project.Id, dossier.NotesItemId!));

        Assert.Equal(["Untitled", "Letter 18"], found.Sources.Select(s => s.Title));
        Assert.Equal("https://example.com/study", Assert.Single(found.Links).Url);
    }

    [Fact]
    public void OlderNotes_OutsideTheLibrary_FindTheSourcesTheyNameById()
    {
        var project = _store.CreateProject("Reading");
        var item = _store.AddMarkdownItem(project.Id, "Letter 18", "Set aside some days.", LibraryItemKind.Source);
        RecoveredSources found = ResearchSourceFinder.Find(
            _store, Notes(null, $"- Source item ids: `{item.Id}`, `0123456789abcdef`\n"));
        Assert.Equal("Letter 18", Assert.Single(found.Sources).Title);
        Assert.Contains("1 source can no longer be found", found.Message);
    }

    [Fact]
    public void OlderNotes_AfterOtherResearchInTheProject_UseTheirOwnRecordedSources()
    {
        var project = _store.CreateProject("Busy");
        var first = ResearchDossierStore.Save(_store, project.Id, "First", "First text.", Notes(null, "- one\n"), [], [], "Research");
        ResearchDossierStore.Save(_store, project.Id, "Second", "Second text.", Notes(null, "- two\n"), [], [], "Research");

        RecoveredSources found = ResearchSourceFinder.Find(_store, Notes(null), new LibraryItemRef(project.Id, first.NotesItemId!));
        Assert.Equal("First", Assert.Single(found.Sources).Title);
    }

    [Fact]
    public void UnrecoverableNotes_SaySo_AndGiveOnlyLinksThatStandInThem()
    {
        string notes = Notes(null) +
            "See https://example.com/real.\n\n## Links to check\n\n- `https://example.com/doubt`\n\n" +
            "## Further reading\n\n- [Seneca](https://example.com/seneca) — letters\n";
        RecoveredSources found = ResearchSourceFinder.Find(_store, notes);
        Assert.Empty(found.Sources);
        Assert.Contains("did not record which sources", found.Message);
        Assert.Contains("2 links come from the text of the notes", found.Message);
        Assert.Equal(["https://example.com/real", "https://example.com/seneca"], found.Links.Select(l => l.Url));
        Assert.Equal("Seneca", found.Links[1].Title);

        Assert.Same(RecoveredSources.None, ResearchSourceFinder.Find(_store, "# My own article\n\nHello https://example.com."));
        Assert.Empty(ResearchSourceFinder.Find(_store, Notes("0123456789abcdef")).Sources);
    }

    [Fact]
    public void ThinkingCheck_UsesOwnTexts_NotModelOutput_ThisArticle_OrPrivateProjects()
    {
        var project = _store.CreateProject("Notes");
        var hidden = _store.CreateProject("Private");
        const string words = "Voluntary hardship helps against fear, and practice keeps a skill alive in the workshop. ";
        LibraryItem own = _store.AddMarkdownItem(project.Id, "Hardship", words + "My note.", LibraryItemKind.Note);
        _store.AddMarkdownItem(project.Id, "Model notes", words + "Model.", LibraryItemKind.Research, createdBy: LibraryCreatedBy.Research);
        LibraryItem article = _store.AddMarkdownItem(project.Id, "This article", words + "Article.", LibraryItemKind.Blog);
        _store.AddMarkdownItem(hidden.Id, "Diary", words + "Private.", LibraryItemKind.Note);
        _store.SetProjectSharing(hidden.Id, ProjectSharing.ThisProjectOnly);

        BlogCheckBasis basis = BlogCheckBases.Thinking(_store, words, 20_000, [article.Id]);
        Assert.Contains("My note.", Assert.Single(basis.Texts).Text);
        Assert.StartsWith("Hardship (your note", basis.Texts[0].Title);

        BlogCheckBasis none = BlogCheckBases.Thinking(_store, words, 20_000, [article.Id, own.Id]);
        Assert.True(none.IsEmpty);
        Assert.Contains("nothing of yours", none.Missing);
    }
}
