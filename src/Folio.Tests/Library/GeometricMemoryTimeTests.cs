using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryTimeTests
{
    private const string OldRate = "The hourly rate for a workshop is 85 euro and travel is included in the price.";
    private const string NewRate = "The hourly rate for a workshop is 110 euro. Travel is a separate line on the invoice.";
    private const string Question = "hourly rate workshop";

    [Fact]
    public void Contradiction_ShowsBothDates_AndSaysWhichIsNewer()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            var result = memory.Query(store, Question, 8_000);
            Assert.Equal(2, result.Hits.Count);
            Assert.Contains("- Date: added 2024-01-08", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("- Date: added 2026-01-05", result.Markdown, StringComparison.Ordinal);
            Assert.Contains("Newer does not mean right", result.Markdown, StringComparison.Ordinal);
            string note = Assert.Single(result.Hits.SelectMany(h => h.TimeNotes!), n => n.StartsWith("Age:", StringComparison.Ordinal));
            Assert.Contains("\"Rate now\"", note, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AgeAlone_NeverMovesAHit()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            string[] Order() => memory.Query(store, Question, 8_000).Hits.Select(h => h.Node.Title + h.Similarity.ToString("0.000000")).ToArray();
            var before = Order();
            GeometricMemoryTimeEvalSet.SetAdded(store, project.Id, old.Id, "1990-01-01");
            Assert.Equal(before, Order());
            GeometricMemoryTimeEvalSet.SetAdded(store, project.Id, old.Id, "2026-12-01");
            Assert.Equal(before, Order());
        });
    }

    [Fact]
    public void Mark_PutsTheNewerFirst_AndUndoRestores()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            var before = memory.Query(store, Question, 8_000).Hits.Select(h => h.Node.Title).ToArray();
            Assert.Equal("Hourly rate workshop", before[0]);

            store.SetReplacedBy(project.Id, old.Id, newer.Id);
            var hits = memory.Query(store, Question, 8_000).Hits;
            Assert.Equal(["Rate now", "Hourly rate workshop"], hits.Select(h => h.Node.Title));
            Assert.Contains(hits[1].TimeNotes!, n => n.Contains("replaced by \"Rate now\"", StringComparison.Ordinal));
            Assert.Equal(OldRate, store.ReadItemMarkdown(project.Id, old.Id));

            store.SetReplacedBy(project.Id, old.Id, null);
            Assert.Equal(before, memory.Query(store, Question, 8_000).Hits.Select(h => h.Node.Title));
        });
    }

    [Fact]
    public void Mark_BringsInANewerItemThatDoesNotMatchTheWords()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            var other = Add(store, project, "Tarieven", "Vanaf dit jaar geldt een vast bedrag per dagdeel, inclusief lunch.");
            store.SetReplacedBy(project.Id, newer.Id, other.Id);
            store.SetReplacedBy(project.Id, old.Id, newer.Id);

            // Old, then newer, then the last one: both older items lead to the end of the chain.
            var hits = memory.Query(store, Question, 8_000, topK: 2).Hits;
            Assert.Equal(2, hits.Count);
            Assert.Equal("Tarieven", hits[0].Node.Title);
            Assert.Contains("vast bedrag", hits[0].Excerpt, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void PrivateReplacement_IsNotNamedInASharedSession()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            var secret = store.CreateProject("Secret");
            var hidden = Add(store, secret, "Secret tariff", "Confidential amounts for one client.");
            store.SetReplacedBy(project.Id, old.Id, hidden.Id);
            var result = memory.Query(store, Question, 8_000, excludeProjectIds: [secret.Id]);
            Assert.DoesNotContain("Secret", result.Markdown, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("replaced by a newer item that is not shown here", result.Markdown, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Mark_IsIgnored_WhenTheNewerItemIsDeleted()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            store.SetReplacedBy(project.Id, old.Id, newer.Id);
            store.RemoveItem(project.Id, newer.Id);
            var hit = Assert.Single(memory.Query(store, Question, 8_000).Hits);
            Assert.DoesNotContain(hit.TimeNotes!, n => n.StartsWith("Replaced", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Circles_AreRefused()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            Assert.Throws<InvalidOperationException>(() => store.SetReplacedBy(project.Id, old.Id, old.Id));
            store.SetReplacedBy(project.Id, old.Id, newer.Id);
            Assert.Throws<InvalidOperationException>(() => store.SetReplacedBy(project.Id, newer.Id, old.Id));
            Assert.Throws<InvalidOperationException>(() => store.SetReplacedBy(project.Id, old.Id, "missing"));
            Assert.Equal(newer.Id, store.GetProject(project.Id)!.Items.First(i => i.Id == old.Id).ReplacedByItemId);
        });
    }

    [Fact]
    public void ChangedDate_FollowsTheText_AlsoWhenEditedOutsideFolio()
    {
        WithRates((store, memory, project, old, newer) =>
        {
            string today = GeometricMemoryTime.Day(DateTimeOffset.UtcNow);
            store.UpdateMarkdownItem(project.Id, old.Id, "Hourly rate workshop", OldRate);
            memory.EnsureCurrent(store);
            Assert.Null(memory.FactsFor(old.Id)!.Changed);

            store.UpdateMarkdownItem(project.Id, old.Id, "Hourly rate workshop", OldRate + " Lunch too.");
            memory.EnsureCurrent(store);
            Assert.Equal("added 2024-01-08, changed " + today, GeometricMemoryTime.Label(memory.FactsFor(old.Id)!));

            string file = Path.Combine(store.Root, "projects", project.Id, "files", newer.Id + ".md");
            File.WriteAllText(file, NewRate + " Edited elsewhere.");
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 3, 4, 12, 0, 0, DateTimeKind.Utc));
            foreach (int _ in new[] { 1, 2 })
            {
                memory.EnsureCurrent(store);
                Assert.Equal("added 2026-01-05, changed 2026-03-04", GeometricMemoryTime.Label(memory.FactsFor(newer.Id)!));
            }
        });
    }

    [Fact]
    public void MarkedPairs_InTheTimeSet_AllPutTheCurrentNoteFirst()
    {
        GeometricMemoryTimeEvalTests.WithRoot(root =>
        {
            var store = GeometricMemoryTimeEvalSet.BuildTimeLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            var project = store.ListProjects().Single();
            var titles = GeometricMemoryTimeEvalSet.Notes.ToDictionary(n => n.Id, n => n.Title);
            string ItemId(string id) => project.Items.First(i => i.Title == titles[id]).Id;
            foreach (var query in GeometricMemoryTimeEvalSet.TimeQueries.Where(q => q.Outdated is not null))
            {
                store.SetReplacedBy(project.Id, ItemId(query.Outdated!), ItemId(query.Current));
            }

            var result = GeometricMemoryTimeEvalSet.MeasureTime(store, memory);
            Assert.Equal(1.0, result.CurrentAboveOutdated);
            Assert.Equal(1.0, result.SubjectMrr);
        });
    }

    private static LibraryItem Add(LibraryStore store, LibraryProject project, string title, string text) =>
        store.AddMarkdownItem(project.Id, title, text, LibraryItemKind.Note);

    private static void WithRates(Action<LibraryStore, GeometricMemoryStore, LibraryProject, LibraryItem, LibraryItem> action) =>
        GeometricMemoryTimeEvalTests.WithRoot(root =>
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Notes");
            var old = Add(store, project, "Hourly rate workshop", OldRate);
            var newer = Add(store, project, "Rate now", NewRate);
            Add(store, project, "Compost", "Compost needs carbon, nitrogen, moisture, and air.");
            GeometricMemoryTimeEvalSet.SetAdded(store, project.Id, old.Id, "2024-01-08");
            GeometricMemoryTimeEvalSet.SetAdded(store, project.Id, newer.Id, "2026-01-05");
            action(store, GeometricMemoryStore.ForLibrary(store), project, old, newer);
        });
}
