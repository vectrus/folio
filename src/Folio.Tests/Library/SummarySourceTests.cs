using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

public sealed class SummarySourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Folio-summary-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;

    public SummarySourceTests() => _store = new LibraryStore(_root);

    public void Dispose()
    {
        GeometricMemoryStore.ResetSnapshotsForTests(_root);
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void SavedSummary_IsMarked_WhenItsDocumentChanges()
    {
        var project = _store.CreateProject("Reading");
        var item = _store.AddMarkdownItem(project.Id, "Letter 18", "Set aside some days.", LibraryItemKind.Source);
        var source = SummaryOrigin.Find(_store, new LibraryItemRef(project.Id, item.Id), null, "Set aside some days.").Source!;
        var summary = _store.AddMarkdownItem(
            source.ProjectId, "Summary: Letter 18", "About practice.", LibraryItemKind.Summarize,
            derivedFromItemIds: [source.ItemId], createdBy: LibraryCreatedBy.Summarize);

        Assert.Equal(DerivedSourceState.Current, StateOf(summary));
        _store.UpdateMarkdownItem(project.Id, item.Id, "Letter 18", "Set aside many days.");
        Assert.Equal(DerivedSourceState.Changed, StateOf(summary));
        _store.RemoveItem(project.Id, item.Id);
        Assert.Equal(DerivedSourceState.Removed, StateOf(summary));
    }

    [Fact]
    public void Source_IsTheItemInTheTab_ThenTheFile_ThenTheSameText()
    {
        string file = Path.Combine(_root, "letter.md");
        var project = _store.CreateProject("Reading");
        var inTab = _store.AddMarkdownItem(project.Id, "In the tab", "One.", LibraryItemKind.Source);
        var byFile = _store.AddMarkdownItem(project.Id, "From a file", "Two.", LibraryItemKind.Source, sourceHint: file);
        var sameText = _store.AddMarkdownItem(project.Id, "Same text", "Three.", LibraryItemKind.Source);
        var tab = new LibraryItemRef(project.Id, inTab.Id);

        Assert.Equal(inTab.Id, SummaryOrigin.Find(_store, tab, file, "Three.").Source!.ItemId);
        Assert.Equal(byFile.Id, SummaryOrigin.Find(_store, null, file, "Three.").Source!.ItemId);
        Assert.Equal(sameText.Id, SummaryOrigin.Find(_store, null, null, "Three.").Source!.ItemId);
    }

    [Fact]
    public void DocumentOutsideTheLibrary_HasNoSource_AlsoWhenTheTitleIsKnown()
    {
        var project = _store.CreateProject("Reading");
        _store.AddMarkdownItem(project.Id, "Untitled", "Something else.", LibraryItemKind.Source);
        Assert.Null(SummaryOrigin.Find(_store, null, null, "My own text.").Source);
        Assert.Null(SummaryOrigin.Find(_store, null, @"C:\elsewhere\Untitled.md", "My own text.").Source);
    }

    [Fact]
    public void SummaryFileInAProjectFolder_BecomesASummary_OfTheTextThatWasSummarized()
    {
        var project = _store.CreateProject("Reading");
        var item = _store.AddMarkdownItem(project.Id, "Letter 18", "Set aside some days.", LibraryItemKind.Source);
        var origin = SummaryOrigin.Find(_store, new LibraryItemRef(project.Id, item.Id), null, "Set aside some days.");

        // The document changes while the summary is still an unsaved tab.
        _store.UpdateMarkdownItem(project.Id, item.Id, "Letter 18", "Set aside many days.");
        string file = Path.Combine(_store.GetProject(project.Id)!.WorkspaceRootPath!, "Letter 18 summary.md");
        File.WriteAllText(file, "About practice.");
        var saved = _store.AddMarkdownItem(project.Id, "Letter 18 summary", "About practice.", LibraryItemKind.Source, sourceHint: file);
        _store.RecordSummary(saved.Id, origin);

        var summary = _store.GetProject(project.Id)!.Items.Single(i => i.Id == saved.Id);
        Assert.Equal(LibraryItemKind.Summarize, summary.Kind);
        Assert.Equal(LibraryCreatedBy.Summarize, summary.CreatedBy);
        Assert.Equal([item.Id], summary.DerivedFromItemIds);
        Assert.Equal(DerivedSourceState.Changed, StateOf(summary));

        _store.UpdateMarkdownItem(project.Id, item.Id, "Letter 18", "Set aside some days.");
        Assert.Equal(DerivedSourceState.Current, StateOf(summary));
    }

    [Fact]
    public void RecordSummary_LeavesOtherItemsAlone()
    {
        var project = _store.CreateProject("Reading");
        var document = _store.AddMarkdownItem(project.Id, "Letter", "Text.", LibraryItemKind.Source);
        var note = _store.AddMarkdownItem(project.Id, "Note", "My note.", LibraryItemKind.Note);
        var origin = SummaryOrigin.Find(_store, new LibraryItemRef(project.Id, document.Id), null, "Text.");

        _store.RecordSummary(note.Id, origin);
        _store.RecordSummary(document.Id, origin);
        _store.RecordSummary("0123456789abcdef", origin);

        var items = _store.GetProject(project.Id)!.Items;
        Assert.Equal(LibraryItemKind.Note, items.Single(i => i.Id == note.Id).Kind);
        Assert.Equal(LibraryItemKind.Source, items.Single(i => i.Id == document.Id).Kind);
        Assert.All(items, i => Assert.Empty(i.DerivedFromItemIds));
    }

    private DerivedSourceState StateOf(LibraryItem item) =>
        Assert.Single(new DerivedSources(_store, _store.ListProjects()).StatusOf(item.Id)!.Sources).State;
}
