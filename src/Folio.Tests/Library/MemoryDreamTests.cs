using System.Security.Cryptography;
using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class MemoryDreamTests
{
    private const string Canal =
        "Canal tolls in Delft were recorded beside the observatory stairs. The clerk counted barges at dawn and wrote the names in a ledger. " +
        "Skippers paid with silver coins, grain, or timber when the harbour master agreed. Winter ice closed the lock, so the ledger shows gaps between frost and spring. " +
        "Merchants complained about delays, broken ropes, spoiled cheese, and quarrels over mooring places. The council answered with lanterns, wider quays, trained pilots, and a bell for fog. " +
        "Later historians compared the ledger with church records, weather diaries, tax lists, and letters from families along the river.";
    private const string Shop =
        "Winkelwagen. Voeg toe aan winkelwagen. Bestellen. Verzending. Klantenservice. Account. Inloggen. Toevoegen. Afrekenen. Bezorging.";

    [Fact]
    public void PlantedGarbage_IsFound_AndRareItemIsNot()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal copy", Canal + " Saved copy.");
            Add(store, project, "Blank", "---\n\n***");
            Add(store, project, "Shop page", Shop);
            Add(store, project, "Rare zeolite", "Zeolite catalyst pores adsorb hexane in a dry column.");
            Add(store, project, "Phone", "0612345678");

            var report = MemoryDreamer.Dream(store, memory);

            var duplicate = Assert.Single(report.Suggestions, s => s.Kind == MemoryDreamKind.NearDuplicate);
            Assert.Contains(duplicate.Title, new[] { "Canal notes", "Canal copy" });
            Assert.Equal("Blank", Assert.Single(report.Suggestions, s => s.Kind == MemoryDreamKind.Empty).Title);
            Assert.Equal("Shop page", Assert.Single(report.Suggestions, s => s.Kind == MemoryDreamKind.WebShopText).Title);
            Assert.DoesNotContain(report.Suggestions, s => s.Title is "Rare zeolite" or "Phone");
            Assert.Contains(report.Notes, n => n.Section == MemoryDreamer.StandsAlone && n.Text.Contains("Rare zeolite", StringComparison.Ordinal));
            Assert.True(report.TestQuestions > 0);
        });
    }

    [Theory]
    [InlineData("The hourly rate for a workshop is 85 euro and travel is included in the price.", "The hourly rate for a workshop is 110 euro and travel is included in the price.")]
    [InlineData("The museum does allow photographs in the large hall during the winter exhibition.", "The museum does not allow photographs in the large hall during the winter exhibition.")]
    [InlineData("De sleutel van het magazijn ligt in de bovenste lade van het bureau. Vraag de conciërge om hulp wanneer het slot klemt, want de scharnieren zijn oud en het hout zet uit bij vochtig weer. Leg gereedschap, ladders en verfblikken na gebruik terug op de planken.", "De sleutel van het magazijn ligt niet in de bovenste lade van het bureau. Vraag de conciërge om hulp wanneer het slot klemt, want de scharnieren zijn oud en het hout zet uit bij vochtig weer. Leg gereedschap, ladders en verfblikken na gebruik terug op de planken.")]
    public void DecisiveDifference_IsShown_ButNeverOfferedForHiding(string first, string second)
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "First", first);
            Add(store, project, "Second", second);
            Add(store, project, "Other", "Compost needs carbon, nitrogen, moisture, and air.");
            var report = MemoryDreamer.Dream(store, memory);
            Assert.Empty(report.Suggestions);
            Assert.Contains(report.Notes, n => n.Section == MemoryDreamer.LooksAlike);
        });
    }

    [Fact]
    public void Dream_ChangesNoFile_EvenWhenTheIndexIsBehind()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal copy", Canal + " Saved copy.");
            string file = Path.Combine(store.Root, "projects", project.Id, "files", store.GetProject(project.Id)!.Items[0].Id + ".md");
            File.WriteAllText(file, Canal + " Edited outside Folio.");

            var before = Snapshot(store.Root);
            var loaded = memory.Load();
            var report = MemoryDreamer.Dream(store, memory);
            Assert.NotEmpty(report.Suggestions);
            Assert.Equal(before, Snapshot(store.Root));
            Assert.Same(loaded, memory.Load());
        });
    }

    [Fact]
    public void ListingProjects_LeavesTheGuidanceFilesAlone()
    {
        WithLibrary((store, _, _) =>
        {
            store.ListProjects();
            var before = Snapshot(store.Root);
            store.ListProjects();
            Assert.Equal(before, Snapshot(store.Root));
        });
    }

    [Fact]
    public void AcceptThenUndo_GivesTheSameSearchResults()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal copy", Canal + " Saved copy.");
            Add(store, project, "Harbour crane", "The harbour crane lifts containers beside the quay at dawn.");
            string[] Search() => memory.Query(store, "canal tolls observatory dawn", 8_000).Hits
                .Select(h => h.Node.Title + h.Similarity.ToString("0.000000")).ToArray();

            var before = Search();
            var suggestion = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
            Assert.Null(MemoryDreamer.Accept(store, suggestion));
            Assert.DoesNotContain(memory.Query(store, "canal tolls", 8_000).Hits, h => h.Node.Id == suggestion.NodeId);
            Assert.Contains("Canal tolls", store.ReadItemMarkdown(suggestion.ProjectId, suggestion.ItemId), StringComparison.Ordinal);

            MemoryDreamer.Undo(store, suggestion);
            Assert.Equal(before, Search());
        });
    }

    [Fact]
    public void ChangedItem_OrChangedKeptCopy_IsLeftAlone()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal copy", Canal + " Saved copy.");
            var suggestion = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);

            string kept = store.ReadItemMarkdown(suggestion.KeptProjectId!, suggestion.KeptItemId!);
            store.UpdateMarkdownItem(suggestion.KeptProjectId!, suggestion.KeptItemId!, "Changed", "Something else entirely.");
            Assert.NotNull(MemoryDreamer.Accept(store, suggestion));

            store.UpdateMarkdownItem(suggestion.KeptProjectId!, suggestion.KeptItemId!, "Canal", kept);
            store.UpdateMarkdownItem(suggestion.ProjectId, suggestion.ItemId, "Copy", Canal + " With a new paragraph.");
            Assert.NotNull(MemoryDreamer.Accept(store, suggestion));
            Assert.Empty(store.ListHiddenFromMemory());

            // Hiding both copies one after the other must not be possible either.
            var again = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
            store.HideFromMemory(again.KeptProjectId!, again.KeptItemId!);
            Assert.NotNull(MemoryDreamer.Accept(store, again));
        });
    }

    [Fact]
    public void ManyCopies_LeaveExactlyOne()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            foreach (string word in new[] { "copy", "backup", "archive", "draft" })
            {
                Add(store, project, "Canal " + word, Canal + " Saved " + word + ".");
            }

            var report = MemoryDreamer.Dream(store, memory);
            Assert.Equal(4, report.Suggestions.Count);
            Assert.All(report.Suggestions, s => Assert.DoesNotContain(report.Suggestions, o => o.NodeId == s.KeptNodeId));
            Assert.All(report.Suggestions, s => Assert.Null(MemoryDreamer.Accept(store, s)));
            memory.EnsureCurrent(store);
            Assert.Equal(1, memory.Load().NodeCount);
        });
    }

    [Fact]
    public void OriginalSource_StaysOverModelMadeCopy_AndFocusItemsAreProtected()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal source", Canal);
            store.AddMarkdownItem(project.Id, "Canal summary", Canal + " Summary written afterwards.", LibraryItemKind.Summarize, createdBy: LibraryCreatedBy.Summarize);
            Assert.Equal("Canal summary", Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions).Title);

            var current = store.GetProject(project.Id)!;
            store.UpdateProjectMeta(project.Id, focusItemIds: current.Items.Select(i => i.Id).ToList());
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);
        });
    }

    [Fact]
    public void PrivateProject_IsNotComparedWithOthers()
    {
        WithLibrary((store, memory, project) =>
        {
            var secret = store.CreateProject("Secret");
            store.SetProjectSharing(secret.Id, ProjectSharing.LocalModelsOnly);
            Add(store, project, "Canal notes", Canal);
            Add(store, secret, "Private canal", Canal + " Saved copy.");
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);

            Add(store, secret, "Private canal again", Canal + " Another copy.");
            var suggestion = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
            Assert.Equal(secret.Id, suggestion.ProjectId);
            Assert.Equal(secret.Id, suggestion.KeptProjectId);
        });
    }

    [Fact]
    public void NeverAgain_Holds_UntilTheTextChanges()
    {
        WithLibrary((store, memory, project) =>
        {
            Add(store, project, "Canal notes", Canal);
            Add(store, project, "Canal copy", Canal + " Saved copy.");
            var suggestion = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
            MemoryDreamDecisions.NeverAgain(memory, suggestion);
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);
            string saved = File.ReadAllText(MemoryDreamDecisions.PathFor(memory));
            Assert.DoesNotContain("Canal", saved, StringComparison.OrdinalIgnoreCase);

            memory.Rebuild(store);
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);

            store.UpdateMarkdownItem(suggestion.ProjectId, suggestion.ItemId, suggestion.Title, Canal + " Stored duplicate.");
            Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);

            File.WriteAllText(MemoryDreamDecisions.PathFor(memory), "{ broken");
            Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
        });
    }

    [Fact]
    public void ReplacedItems_AreSuggested_AndTheCurrentOneStays()
    {
        WithRates((store, memory, project, a, b, c) =>
        {
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);
            store.SetReplacedBy(project.Id, a.Id, b.Id);
            store.SetReplacedBy(project.Id, b.Id, c.Id);

            // Both older ones point at the end of the chain.
            var before = Snapshot(store.Root);
            var report = MemoryDreamer.Dream(store, memory);
            Assert.Equal(before, Snapshot(store.Root));
            Assert.Equal(["Rate 2024", "Rate 2025"], report.Suggestions.Select(s => s.Title));
            Assert.All(report.Suggestions, s => Assert.Equal(MemoryDreamKind.Replaced, s.Kind));
            Assert.All(report.Suggestions, s => Assert.Equal(c.Id, s.KeptItemId));
            Assert.DoesNotContain(report.Notes, n => n.Section == MemoryDreamer.LooksAlike);

            Assert.All(report.Suggestions, s => Assert.Null(MemoryDreamer.Accept(store, s)));
            Assert.Equal(["Rate 2026"], memory.Query(store, "hourly rate workshop", 8_000).Hits.Select(h => h.Node.Title));
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);

            MemoryDreamer.Undo(store, report.Suggestions[0]);
            Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);
        });
    }

    [Fact]
    public void ReplacedItem_IsLeftAlone_WhenTheMarkOrTheNewerItemIsGone()
    {
        WithRates((store, memory, project, a, b, c) =>
        {
            store.SetReplacedBy(project.Id, a.Id, c.Id);
            var suggestion = Assert.Single(MemoryDreamer.Dream(store, memory).Suggestions);

            store.SetReplacedBy(project.Id, a.Id, null);
            Assert.NotNull(MemoryDreamer.Accept(store, suggestion));
            store.SetReplacedBy(project.Id, a.Id, b.Id);
            Assert.NotNull(MemoryDreamer.Accept(store, suggestion));

            // Hiding the old one while the newer one is hidden would leave nothing.
            store.SetReplacedBy(project.Id, a.Id, c.Id);
            store.HideFromMemory(project.Id, c.Id);
            Assert.NotNull(MemoryDreamer.Accept(store, suggestion));
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);
            Assert.Single(store.ListHiddenFromMemory());
        });
    }

    [Fact]
    public void ReplacedByAPrivateItem_OrInFocus_IsNotSuggested()
    {
        WithRates((store, memory, project, a, b, c) =>
        {
            var secret = store.CreateProject("Secret");
            store.SetProjectSharing(secret.Id, ProjectSharing.ThisProjectOnly);
            var hidden = store.AddMarkdownItem(secret.Id, "Secret tariff", "Confidential amounts for one client.", LibraryItemKind.Note);
            store.SetReplacedBy(project.Id, a.Id, hidden.Id);
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);

            store.SetReplacedBy(project.Id, a.Id, c.Id);
            store.UpdateProjectMeta(project.Id, focusItemIds: [a.Id]);
            Assert.Empty(MemoryDreamer.Dream(store, memory).Suggestions);
        });
    }

    private static void WithRates(
        Action<LibraryStore, GeometricMemoryStore, LibraryProject, LibraryItem, LibraryItem, LibraryItem> action) =>
        WithLibrary((store, memory, project) =>
        {
            LibraryItem Rate(string year, string amount) => store.AddMarkdownItem(
                project.Id,
                "Rate " + year,
                $"The hourly rate for a workshop is {amount} euro and travel is included in the price.",
                LibraryItemKind.Note);
            var a = Rate("2024", "85");
            var b = Rate("2025", "95");
            var c = Rate("2026", "110");
            Add(store, project, "Canal notes", Canal);
            action(store, memory, project, a, b, c);
        });

    [Fact]
    public void EmptyLibrary_AndCancellation_Work()
    {
        WithLibrary((store, memory, project) =>
        {
            var report = MemoryDreamer.Dream(store, memory);
            Assert.Equal(0, report.ItemCount);
            Assert.Contains("nothing to clean up", MemoryDreamPanel.Summarize(report), StringComparison.Ordinal);

            Add(store, project, "Canal notes", Canal);
            using var source = new CancellationTokenSource();
            source.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => MemoryDreamer.Dream(store, memory, source.Token));
        });
    }

    [Fact]
    public void Dream_OnTheEvaluationLibrary_RemovesCopiesWithoutCostingAnswers()
    {
        WithLibrary((store, memory, project) =>
        {
            foreach (var doc in GeometricMemoryEvalSet.Documents)
            {
                Add(store, project, doc.Title, doc.Markdown);
                if (doc.Id != "long-book-en" && !doc.Id.StartsWith("shop", StringComparison.Ordinal))
                {
                    Add(store, project, doc.Title + " (copy)", doc.Markdown + "\nSaved copy.");
                }
            }

            var report = MemoryDreamer.Dream(store, memory);
            Assert.InRange(report.Suggestions.Count(s => s.Kind == MemoryDreamKind.NearDuplicate), 27, 31);
            Assert.All(report.Suggestions, s => Assert.Null(MemoryDreamer.Accept(store, s)));
            memory.EnsureCurrent(store);

            // Which of two copies stays is up to the dream, so compare titles without the suffix.
            int right = GeometricMemoryEvalSet.Queries.Where(q => q.MentionText is null).Count(q =>
            {
                var expected = GeometricMemoryEvalSet.Documents.Where(d => q.ExpectedIds.Contains(d.Id)).Select(d => d.Title).ToHashSet();
                return memory.Query(store, q.Text, 12_000, topK: 5).Hits.Take(1).Any(h => expected.Contains(h.Node.Title.Replace(" (copy)", "")));
            });
            Assert.Equal(GeometricMemoryEvalSet.Queries.Count(q => q.MentionText is null), right);
        });
    }

    [Fact]
    public void Dream_HasNoModelNetworkOrDeleteCall()
    {
        string source = File.ReadAllText(Path.Combine(FindApp(), "Library", "MemoryDream.cs"));
        foreach (string forbidden in new[] { "HttpClient", "Ollama", "IAiClient", "WebSearch", "RemoveItem(", "File.Delete", "UpdateMarkdownItem" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    private static string FindApp()
    {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "Folio.App");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "Folio.App"));
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    private static void Add(LibraryStore store, LibraryProject project, string title, string text) =>
        store.AddMarkdownItem(project.Id, title, text, LibraryItemKind.Source);

    private static string[] Snapshot(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .OrderBy(f => f, StringComparer.Ordinal)
        .Select(f => f + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) + ":" + File.GetLastWriteTimeUtc(f).Ticks)
        .ToArray();

    private static void WithLibrary(Action<LibraryStore, GeometricMemoryStore, LibraryProject> action) =>
        GeometricMemoryTimeEvalTests.WithRoot(root =>
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Notes");
            action(store, GeometricMemoryStore.ForLibrary(store), project);
        });
}
