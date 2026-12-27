using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemorySelectionTests
{
    private const string Canal =
        "Canal tolls in Delft were recorded beside the observatory stairs. The clerk counted barges at dawn and wrote the names in a ledger. " +
        "Skippers paid with silver coins, grain, or timber when the harbour master agreed. Winter ice closed the lock, so the ledger shows gaps between frost and spring. " +
        "Merchants complained about delays, broken ropes, spoiled cheese, and quarrels over mooring places.";

    [Fact]
    public void QuestionWithoutAnAnswer_GivesNoHitsAndNoPromptText()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Compost", "Compost needs carbon, nitrogen, moisture, and air. Turn the heap in spring.");
            const string question = "violin varnish recipe drying slowly in spring";
            var result = memory.Query(store, question, 8_000);
            Assert.Empty(result.Hits);
            Assert.Equal(string.Empty, result.Markdown);

            // A person who searches still sees what comes nearest.
            Assert.NotEmpty(memory.Query(store, question, 8_000, includeWeak: true).Hits);
        });
    }

    [Fact]
    public void NearDuplicates_ShareOnePlace_AndTheOriginalSourceStandsForThem()
    {
        WithLibrary((store, memory, project) =>
        {
            store.AddMarkdownItem(project.Id, "Canal rewrite", Canal + " Rewritten.", LibraryItemKind.Summarize, createdBy: LibraryCreatedBy.Summarize);
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal web copy", Canal + " Saved copy.");
            Add(store, project, "Delft stairs", "The observatory stairs in Delft were repaired after the storm; tolls paid for the canal bricks.");

            var result = memory.Query(store, "canal tolls Delft observatory", 12_000);
            var group = Assert.Single(result.Hits, h => h.Node.Title.StartsWith("Canal", StringComparison.Ordinal));
            Assert.True(GeometricMemoryPassages.IsOriginalSource(group.Node));
            Assert.Equal(2, group.AlsoStoredAs!.Count);
            Assert.Contains("Canal tolls in Delft", group.Excerpt, StringComparison.Ordinal);
            Assert.Contains("Also stored, almost the same text", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("Canal rewrite", result.Markdown, StringComparison.Ordinal);
            Assert.Contains(result.Hits, h => h.Node.Title == "Delft stairs");

            Assert.Equal(4, memory.Query(store, "canal tolls Delft observatory", 12_000, includeWeak: true).Hits.Count);
        });
    }

    [Fact]
    public void TextsThatDifferInANumber_StayTwoHits_WithBothPassages()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Rate old", "The hourly rate for a workshop is 85 euro and travel is included in the price.");
            Add(store, project, "Rate new", "The hourly rate for a workshop is 110 euro and travel is included in the price.");
            Add(store, project, "Canal notes", Canal);
            var result = memory.Query(store, "hourly rate workshop", 8_000);
            Assert.Equal(2, result.Hits.Count);
            Assert.All(result.Hits, h => Assert.Contains("one may be out of date", h.RelatedTo ?? string.Empty, StringComparison.Ordinal));
            Assert.All(result.Hits, h => Assert.Contains(h.Excerpt.Trim(), result.Markdown, StringComparison.Ordinal));
            Assert.Contains("85 euro and travel", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("110 euro and travel", result.Markdown, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ExcludedNearDuplicate_IsNotNamed()
    {
        WithLibrary((store, memory, project) =>
        {
            var secret = store.CreateProject("Secret");
            Add(store, project, "Canal notes", Canal);
            Add(store, secret, "Private canal", Canal + " Saved copy.");
            var result = memory.Query(store, "canal tolls Delft", 8_000, excludeProjectIds: [secret.Id]);
            Assert.Single(result.Hits);
            Assert.DoesNotContain("Private canal", result.Markdown, StringComparison.Ordinal);
        });
    }

    private static void Add(LibraryStore store, LibraryProject project, string title, string text) =>
        store.AddMarkdownItem(project.Id, title, text, LibraryItemKind.Source);

    private static void WithLibrary(Action<LibraryStore, GeometricMemoryStore, LibraryProject> action) =>
        GeometricMemoryTimeEvalTests.WithRoot(root =>
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Notes");
            action(store, GeometricMemoryStore.ForLibrary(store), project);
        });
}
