using System.Text.Json.Nodes;
using Folio.App;
using Folio.App.Library;
using Folio.Tests.Ui;

namespace Folio.Tests.Library;

public class DerivedSourcesTests
{
    private const string Report = "The canal lock opens at dawn and the keeper writes every barge in the ledger.";
    private const string Summary = "In short: barges pass the canal lock from dawn, each one noted by the keeper.";

    [Fact]
    public void UnchangedSource_HasNoLabel_AlsoAfterRenameOrMove()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            Assert.Equal(DerivedSourceState.Current, Status(store, summary)!.State);
            Assert.Null(Status(store, source));

            store.UpdateMarkdownItem(project.Id, source.Id, "Another title", Report);
            store.MoveItem(project.Id, source.Id, store.CreateProject("Archive").Id);
            var status = Status(store, summary)!;
            Assert.Equal(DerivedSourceState.Current, status.State);
            Assert.Null(status.Label);
            Assert.Null(status.PromptNote);
        });
    }

    [Fact]
    public void ChangedSource_IsLabelled_AndNothingElseChanges()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            var other = store.AddMarkdownItem(project.Id, "Lock keeper", "A keeper of the canal lock sleeps by day.", LibraryItemKind.Note);
            var second = store.AddMarkdownItem(project.Id, "About the keeper", "Short: the lock keeper sleeps by day.", LibraryItemKind.Summarize, derivedFromItemIds: [other.Id]);
            store.UpdateMarkdownItem(project.Id, source.Id, source.Title, Report + " Closed on Sunday.");

            Assert.Equal("source changed", Status(store, summary)!.Label);
            Assert.Contains("\"Canal report\"", Status(store, summary)!.Detail, StringComparison.Ordinal);
            Assert.Null(Status(store, second)!.Label);
            Assert.Equal(Summary, store.ReadItemMarkdown(project.Id, summary.Id));
            Assert.All(store.GetProject(project.Id)!.Items, i => Assert.False(i.HiddenFromMemory));

            // Back to the old text: the summary fits again.
            store.UpdateMarkdownItem(project.Id, source.Id, source.Title, Report);
            Assert.Equal(DerivedSourceState.Current, Status(store, summary)!.State);
        });
    }

    [Fact]
    public void SourceEditedOutsideFolio_IsNoticed()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            File.WriteAllText(
                Path.Combine(store.Root, "projects", project.Id, "files", source.Id + ".md"),
                Report + " Edited elsewhere.");
            Assert.Equal(DerivedSourceState.Changed, Status(store, summary)!.State);
        });
    }

    [Fact]
    public void RemovedSource_IsLabelled_UntilItIsRestored()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            store.RemoveItem(project.Id, source.Id);
            Assert.Equal("source removed", Status(store, summary)!.Label);

            store.RestoreTrash(store.ListTrash().Single(t => t.Item.Id == source.Id).TrashDirectory!);
            Assert.Equal(DerivedSourceState.Current, Status(store, summary)!.State);
        });
    }

    [Fact]
    public void RemovedSource_ThatAnotherProjectStillKeeps_HasNoLabel()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            var elsewhere = store.CreateProject("Elsewhere");
            Assert.True(store.AddMarkdownItemDetailed(elsewhere.Id, "Copy", Report, LibraryItemKind.Source).Linked);
            store.RemoveItem(project.Id, source.Id, removeEverywhere: false);
            Assert.DoesNotContain(store.ListProjects().SelectMany(p => p.Items), i => i.Id == source.Id);
            Assert.Equal(DerivedSourceState.Current, Status(store, summary)!.State);
        });
    }

    [Fact]
    public void SourceThroughALink_IsFollowed()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            var elsewhere = store.CreateProject("Elsewhere");
            var link = store.AddMarkdownItem(elsewhere.Id, "Copy", Report, LibraryItemKind.Source);
            Assert.True(link.IsLink);
            var made = store.AddMarkdownItem(elsewhere.Id, "From the link", "Dawn is when it opens.", LibraryItemKind.Summarize, derivedFromItemIds: [link.Id]);
            Assert.Equal(DerivedSourceState.Current, Status(store, made)!.State);
            store.UpdateMarkdownItem(project.Id, source.Id, source.Title, Report + " Closed on Sunday.");
            Assert.Equal(DerivedSourceState.Changed, Status(store, made)!.State);
        });
    }

    [Fact]
    public void OlderItem_SaysUnknown_UntilAChangeIsCertain()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            ForgetHashes(store, project.Id, summary.Id);
            Assert.Equal("source changes unknown", Status(store, summary)!.Label);
            store.UpdateMarkdownItem(project.Id, source.Id, source.Title, Report + " Closed on Sunday.");
            Assert.Equal("source changed", Status(store, summary)!.Label);
        });
    }

    [Fact]
    public void Sessions_GetTheRemark_WithoutTheNameOfTheSource()
    {
        WithSummary((store, memory, project, source, summary) =>
        {
            var secret = store.CreateProject("Secret");
            store.MoveItem(project.Id, source.Id, secret.Id);
            store.UpdateMarkdownItem(secret.Id, source.Id, "Hush report", Report + " Closed on Sunday.");

            var result = memory.Query(store, "barges canal lock keeper", 8_000, excludeProjectIds: [secret.Id]);
            Assert.Contains("- Sources: this was made from 1 other item(s); 1 changed since this was saved.", result.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("Hush", result.Markdown, StringComparison.Ordinal);

            string attached = LibraryContextBuilder.Build(store, project.Id, null, 8_000).Markdown;
            Assert.Contains("1 changed since this was saved", attached, StringComparison.Ordinal);
            Assert.DoesNotContain("Hush", attached, StringComparison.Ordinal);
        });
    }

    /// <summary>Set FOLIO_DREAM_SHOTS to a folder to also save pictures.</summary>
    [Fact]
    public void Windows_ShowTheLabels()
    {
        string? shots = Environment.GetEnvironmentVariable("FOLIO_DREAM_SHOTS");
        string pictures = string.IsNullOrWhiteSpace(shots) ? WpfTestHost.TempFolder("Folio-sources-shots-") : shots;
        try
        {
            WithSummary((store, memory, project, source, summary) =>
            {
                store.UpdateMarkdownItem(project.Id, source.Id, source.Title, Report + " Closed on Sunday.");
                var gone = store.AddMarkdownItem(project.Id, "Gone", "The bell rings twice when fog comes in.", LibraryItemKind.Source);
                store.AddMarkdownItem(project.Id, "Talk about fog", "Two rings mean fog.", LibraryItemKind.Discuss, derivedFromItemIds: [gone.Id]);
                store.RemoveItem(project.Id, gone.Id);
                var older = store.AddMarkdownItem(project.Id, "Older summary", "From dawn the lock opens.", LibraryItemKind.Summarize, derivedFromItemIds: [source.Id]);
                ForgetHashes(store, project.Id, older.Id);
                store.AddMarkdownItem(project.Id, "Fresh summary", "Closed on Sunday, else open from dawn.", LibraryItemKind.Summarize, derivedFromItemIds: [source.Id]);

                WpfTestHost.RunSta(() =>
                {
                    WindowScreenshot.Capture(
                        new LibraryWindow((_, _) => { }, store: store) { Width = 1100, Height = 640 },
                        Path.Combine(pictures, "sources-library.png"),
                        1.0,
                        w =>
                        {
                            var labels = ((LibraryWindow)w).ItemList.Items.OfType<LibraryItem>()
                                .ToDictionary(i => i.Title, i => i.SourceStatus?.Label);
                            Assert.Equal("source changed", labels["Canal summary"]);
                            Assert.Equal("source removed", labels["Talk about fog"]);
                            Assert.Equal("source changes unknown", labels["Older summary"]);
                            Assert.Null(labels["Fresh summary"]);
                            Assert.Null(labels["Canal report"]);
                        });
                    WindowScreenshot.Capture(
                        new MemoryWindow((_, _) => { }, store) { Width = 1280, Height = 800 },
                        Path.Combine(pictures, "sources-memory.png"),
                        1.0,
                        w =>
                        {
                            var window = (MemoryWindow)w;
                            window.NodeList.SelectedItem = window.NodeList.Items.OfType<GeometricMemoryNode>().Single(n => n.Title == "Canal summary");
                            Assert.Contains("Changed since this was saved: \"Canal report\".", window.DetailDateForTests, StringComparison.Ordinal);
                        });
                });

                var hit = memory.Query(store, "barges canal lock keeper", 8_000, includeWeak: true).Hits.Single(h => h.Node.ItemId == summary.Id);
                Assert.EndsWith("source changed", new MemorySearchDialog.MemoryHitChoice(hit).DisplayLabel, StringComparison.Ordinal);
            });
        }
        finally
        {
            if (string.IsNullOrWhiteSpace(shots))
            {
                Directory.Delete(pictures, recursive: true);
            }
        }
    }

    private static DerivedSourceStatus? Status(LibraryStore store, LibraryItem item) =>
        new DerivedSources(store, store.ListProjects()).StatusOf(item.Id);

    /// <summary>Makes the item look as if an earlier Folio had saved it.</summary>
    private static void ForgetHashes(LibraryStore store, string projectId, string itemId)
    {
        string path = Path.Combine(store.Root, "projects", projectId, "project.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(json["Items"]!.AsArray().First(i => (string?)i!["Id"] == itemId)!.AsObject().Remove("SourceHashes"));
        File.WriteAllText(path, json.ToJsonString());
    }

    private static void WithSummary(Action<LibraryStore, GeometricMemoryStore, LibraryProject, LibraryItem, LibraryItem> action) =>
        GeometricMemoryTimeEvalTests.WithRoot(root =>
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Canal");
            var source = store.AddMarkdownItem(project.Id, "Canal report", Report, LibraryItemKind.Source);
            var summary = store.AddMarkdownItem(project.Id, "Canal summary", Summary, LibraryItemKind.Summarize, derivedFromItemIds: [source.Id]);
            action(store, GeometricMemoryStore.ForLibrary(store), project, source, summary);
        });
}
