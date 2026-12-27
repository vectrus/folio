using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG8SmokeTests
{
    [Fact]
    public void CopiedLibrary_MigrateAnalyzeHideRestoreDeleteAndQuery()
    {
        string? root = Environment.GetEnvironmentVariable("FOLIO_SMOKE_ROOT");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return;
        }

        var store = new LibraryStore(root);
        store.EnsureInitialized();
        var memory = GeometricMemoryStore.ForLibrary(store);
        memory.EnsureCurrent(store);
        memory.ComputeLayout(store);
        var index = memory.Load();
        Assert.True(index.NodeCount >= 0);

        var report = GeometricMemoryAnalyzer.Analyze(store, memory);
        Assert.Contains("not a finding", report.Method, StringComparison.Ordinal);
        Assert.Contains(report.Lines, l => l.Section == "Health");

        var project = store.ListProjects().FirstOrDefault() ?? store.CreateProject("Smoke");
        var item = store.AddMarkdownItem(
            project.Id,
            "Smoke memory item",
            "Smoke passage about harbour cranes and quay lights.",
            LibraryItemKind.Note,
            createdBy: LibraryCreatedBy.User);
        memory.EnsureCurrent(store);
        Assert.Contains(memory.Load().Nodes, n => n.ItemId == item.Id);

        store.HideFromMemory(project.Id, item.Id);
        memory.EnsureCurrent(store);
        Assert.DoesNotContain(memory.Load().Nodes, n => n.ItemId == item.Id);
        store.RestoreToMemory(project.Id, item.Id);
        memory.EnsureCurrent(store);
        Assert.Contains(memory.Load().Nodes, n => n.ItemId == item.Id);

        store.RemoveItem(project.Id, item.Id);
        var trash = Assert.Single(store.ListTrash(), t => t.Item?.Id == item.Id);
        var restored = store.RestoreTrash(trash.TrashDirectory!);
        Assert.Equal(item.Id, restored.Id);
        Assert.Contains("harbour cranes", store.ReadItemMarkdown(project.Id, restored.Id), StringComparison.Ordinal);

        var query = memory.Query(store, "harbour cranes quay lights", 4_000);
        Assert.Contains(query.Hits, h => h.Node.ItemId == restored.Id);

        var sources = GeometricMemoryAnalyzer.ToSessionSources(
            store,
            memory.Load(),
            new[] { GeometricMemoryMath.NodeId(project.Id, restored.Id) });
        Assert.Single(sources);

        store.HideFromMemory(project.Id, restored.Id);
    }

    [Fact]
    public void MemoryWindow_OpensOnCopiedLibrary()
    {
        string? root = Environment.GetEnvironmentVariable("FOLIO_SMOKE_ROOT");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return;
        }

        var thread = new Thread(() =>
        {
            var store = new LibraryStore(root);
            var window = new MemoryWindow((_, _) => { }, store);
            window.Close();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
