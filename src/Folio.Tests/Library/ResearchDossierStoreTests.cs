using Folio.App;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Library;

public class ResearchDossierStoreTests
{
    [Fact]
    public void Save_KeepsOriginalDocumentSourcesAndNotesTogether_ThenContinueRestoresThem()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-dossier-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Whitehead notes");
            var pasted = SessionSourceIngest.FromPastedText(
                "Agent briefing",
                "A second agent summarised Whitehead on events and process.",
                saveToMemory: false)!;
            var sources = new[]
            {
                new SessionSource(
                    "Process and Reality",
                    SessionSourceKind.File,
                    "Alfred North Whitehead writes that reality is process.",
                    hint: @"C:\books\whitehead.pdf"),
                pasted,
            };
            var links = new[]
            {
                new WebSearchHit("SEP Whitehead", "https://example.com/whitehead", "Overview.", "test"),
            };

            var dossier = ResearchDossierStore.Save(
                store,
                project.Id,
                "Planning conversation",
                "A blogger plans a post and refers to a book.",
                "# Research notes\n\nPrior findings about Whitehead.",
                sources,
                links,
                "Research");

            Assert.False(string.IsNullOrWhiteSpace(dossier.OriginalItemId));
            Assert.False(string.IsNullOrWhiteSpace(dossier.NotesItemId));
            Assert.True(dossier.SourceItemIds.Count >= 2);

            var reloaded = store.GetProject(project.Id)!;
            Assert.Contains(reloaded.Items, i => i.Kind == LibraryItemKind.Source && i.Title == "Planning conversation");
            Assert.Contains(reloaded.Items, i => i.Kind == LibraryItemKind.Source && i.Title == "Process and Reality");
            Assert.Contains(reloaded.Items, i => i.Kind == LibraryItemKind.Source && i.Title == "Agent briefing");
            Assert.Contains(reloaded.Items, i => i.Kind == LibraryItemKind.Research);
            Assert.True(File.Exists(ResearchDossierStore.PathFor(store, project.Id)));

            var load = ResearchDossierStore.LoadForContinue(store, project.Id);
            Assert.Contains("refers to a book", load.DocumentMarkdown);
            Assert.Contains("Prior findings about Whitehead", load.PriorNotes);
            Assert.Contains(load.Sources, s => s.Title == "Process and Reality" && s.Markdown.Contains("reality is process"));
            Assert.Contains(load.Sources, s => s.Title == "Agent briefing" && s.Markdown.Contains("events and process"));
            Assert.Contains(load.FurtherReading, h => h.Url == "https://example.com/whitehead");
            Assert.DoesNotContain(load.Sources, s => s.Title == "Planning conversation");

            var updated = ResearchDossierStore.Save(
                store,
                project.Id,
                "Planning conversation",
                "A blogger plans a post and refers to a book.",
                "# Research notes\n\nExpanded findings about Whitehead.",
                sources,
                links,
                "Research",
                notesItemId: dossier.NotesItemId);

            Assert.Equal(dossier.NotesItemId, updated.NotesItemId);
            var afterContinue = store.GetProject(project.Id)!;
            Assert.Contains(afterContinue.Items, i => i.Id == updated.NotesItemId && i.Kind == LibraryItemKind.Research);
            Assert.Contains(
                "Expanded findings about Whitehead",
                store.ReadItemMarkdown(project.Id, updated.NotesItemId!));
            var continued = ResearchDossierStore.LoadForContinue(store, project.Id);
            Assert.Contains("Expanded findings about Whitehead", continued.PriorNotes);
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
    public void Continue_FromLibrarySources_IncludesOriginalMentionedBookAndLinks()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-continue-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Blog posts");
            store.AddMarkdownItem(
                project.Id,
                "Idee, geen AI blogpost",
                "It leads to your book. See https://noordboek.nl/boek/tegen-technocratie/",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Een dagje geen AI research",
                "# Research notes: Untitled\n\n- Model A: test\n\n## A (test)\n\n## 1) Subject summary\n\nDo not forget Tegen technocratie by Kristensen.\n",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "Blog draft",
                "# Blog draft: Intent\n\nA draft that mentions Kristensen and https://standardebooks.org/ebooks/seneca/moral-letters-to-lucilius/richard-m-gummere/text/letter-18",
                LibraryItemKind.Source);

            var memory = store.CreateProject("Geometric memory", role: MemoryLibraryStore.ProjectRole);
            store.AddMarkdownItem(
                memory.Id,
                "combined",
                "---\ntitle: \"The Stoic Architect\"\n---\nKristensen and technocracy.",
                LibraryItemKind.Source,
                sourceHint: @"C:\books\combined.md");
            store.AddMarkdownItem(
                memory.Id,
                "Tegen technocratie publisher page",
                "Publisher page for the book.",
                LibraryItemKind.Source,
                sourceHint: "https://noordboek.nl/boek/tegen-technocratie/");

            var listed = ResearchDossierStore.ListRecent(store);
            Assert.Contains(listed, d => d.ProjectId == project.Id);
            Assert.DoesNotContain(listed, d => d.ProjectId == memory.Id);

            var load = ResearchDossierStore.TryLoadForOpenDocument(store, "Blog draft");
            Assert.NotNull(load);
            Assert.Equal("Blog draft", load!.DocumentTitle);
            Assert.Contains("Subject summary", load.PriorNotes);
            Assert.Contains(load.Sources, s => s.Title == "Idee, geen AI blogpost");
            Assert.Contains(load.Sources, s => s.Markdown.Contains("The Stoic Architect") || s.Title.Contains("technocratie", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(load.Sources, s => s.Title.Contains("(human)", StringComparison.OrdinalIgnoreCase) || s.Title.Contains("(AI)", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(store.GetProject(project.Id)!.Items, i => i.IsCompanionCopy);
            Assert.Contains(load.FurtherReading, h => h.Url.Contains("noordboek.nl", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(load.FurtherReading, h => h.Url.Contains("letter-18", StringComparison.OrdinalIgnoreCase));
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
