using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG2Tests
{
    [Fact]
    public void ContentChange_WithoutCountChange_UpdatesIndex()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Edit");
            var item = store.AddMarkdownItem(
                project.Id,
                "Battery notes",
                "Lithium iron phosphate thermal stability.",
                LibraryItemKind.Source);
            var memory = GeometricMemoryStore.ForLibrary(store);
            Assert.Contains(
                memory.Load().Nodes.Single().Tf.Keys,
                k => k.Contains("lithium", StringComparison.Ordinal));

            string path = FindMarkdown(root, item.Id);
            File.WriteAllText(path, "Sourdough starter needs flour and water until the loaf rises.");
            memory.EnsureCurrent(store);

            var node = memory.Load().Nodes.Single();
            Assert.Contains(node.Tf.Keys, k => k.Contains("sourdough", StringComparison.Ordinal));
            Assert.DoesNotContain(node.Tf.Keys, k => k.Contains("lithium", StringComparison.Ordinal));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void UnreadableItem_DoesNotRebuildOnSecondQuery()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Skip");
            store.AddMarkdownItem(project.Id, "Keep", "photosynthesis chlorophyll sunlight", LibraryItemKind.Source);
            var broken = store.AddMarkdownItem(project.Id, "Broken", "temporary body about rivers", LibraryItemKind.Source);
            // A document that is gone leaves the library. One that another program holds is only unreadable.
            using var held = new FileStream(FindMarkdown(root, broken.Id), FileMode.Open, FileAccess.Read, FileShare.None);
            File.Delete(Path.Combine(root, "memory", "memory.json"));
            GeometricMemoryStore.ResetSnapshotsForTests(root);

            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.Query(store, "photosynthesis chlorophyll", maxCharacters: 4_000);
            var first = memory.Load();
            Assert.Single(first.Nodes);
            Assert.Single(first.Skipped);
            var stamp = first.UpdatedUtc;

            memory.Query(store, "photosynthesis chlorophyll", maxCharacters: 4_000);
            var second = memory.Load();
            Assert.Equal(stamp, second.UpdatedUtc);
            Assert.Single(second.Skipped);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void InterruptedWrite_LoadsBackupIndex()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Crash");
            store.AddMarkdownItem(project.Id, "Keep", "roman roads layered stone", LibraryItemKind.Source);
            var memory = GeometricMemoryStore.ForLibrary(store);
            Assert.True(File.Exists(memory.BackupIndexPath) || File.Exists(memory.IndexPath));
            File.Copy(memory.IndexPath, memory.BackupIndexPath, overwrite: true);
            File.WriteAllText(memory.IndexPath, "{ this is not valid json");

            GeometricMemoryStore.ResetSnapshotsForTests(root);
            var recovered = GeometricMemoryStore.ForLibrary(store);
            var index = recovered.Load();
            Assert.Equal(1, index.NodeCount);
            Assert.False(string.IsNullOrWhiteSpace(index.LoadWarning) || string.IsNullOrWhiteSpace(recovered.LastLoadWarning));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void IncrementalUpdates_MatchFullRebuild()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var alpha = store.CreateProject("Alpha");
            var beta = store.CreateProject("Beta");
            var rng = new Random(20261226);
            var items = new List<(string ProjectId, string ItemId)>();
            string[] bodies =
            [
                "Lithium iron phosphate thermal stability cycle life.",
                "Sourdough starter flour water loaf crumb.",
                "Warmtepomp isolatie aanvoertemperatuur rendement.",
                "Roman roads layered stone milestones forts.",
                "Exoplanet transit photometry orbital period.",
            ];

            for (int i = 0; i < 12; i++)
            {
                var project = i % 2 == 0 ? alpha : beta;
                var item = store.AddMarkdownItem(
                    project.Id,
                    "Item " + i,
                    bodies[i % bodies.Length] + " n" + i,
                    LibraryItemKind.Source);
                items.Add((project.Id, item.Id));
            }

            for (int i = 0; i < 6; i++)
            {
                var pick = items[rng.Next(items.Count)];
                string path = FindMarkdown(root, pick.ItemId);
                File.WriteAllText(path, bodies[rng.Next(bodies.Length)] + " edit" + i + " unique" + rng.Next(1000));
            }

            var drop = items[0];
            store.RemoveItem(drop.ProjectId, drop.ItemId);
            items.RemoveAt(0);

            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            var incremental = Snapshot(memory.Load());

            memory.Rebuild(store);
            var rebuilt = Snapshot(memory.Load());
            Assert.Equal(incremental.Ids, rebuilt.Ids);
            Assert.Equal(incremental.Neighbors, rebuilt.Neighbors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ParallelAddsAndQueries_LoseNothing()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Parallel");
            var memory = GeometricMemoryStore.ForLibrary(store);
            Parallel.For(0, 20, i =>
            {
                store.AddMarkdownItem(
                    project.Id,
                    "Parallel " + i,
                    "unique-token-" + i + " battery cathode thermal cycle " + i,
                    LibraryItemKind.Source);
                memory.Query(store, "battery cathode thermal", maxCharacters: 2_000);
            });

            memory.EnsureCurrent(store);
            Assert.Equal(20, memory.Load().NodeCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void SchemaVersion1_Migrates_AndBackupExists()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Legacy");
            store.AddMarkdownItem(project.Id, "Legacy item", "photosynthesis chlorophyll sunlight", LibraryItemKind.Source);

            var memory = GeometricMemoryStore.ForLibrary(store);
            string json = File.ReadAllText(memory.IndexPath);
            json = json.Replace("\"SchemaVersion\":2", "\"SchemaVersion\":1", StringComparison.Ordinal)
                .Replace("\"SchemaVersion\": 2", "\"SchemaVersion\": 1", StringComparison.Ordinal);
            File.WriteAllText(memory.IndexPath, json);
            GeometricMemoryStore.ResetSnapshotsForTests(root);

            var migrating = GeometricMemoryStore.ForLibrary(store);
            migrating.EnsureCurrent(store);
            Assert.Equal(2, migrating.Load().SchemaVersion);
            Assert.True(Directory.Exists(Path.Combine(root, "backups")));
            Assert.Contains(
                Directory.GetDirectories(Path.Combine(root, "backups")),
                d => d.Contains("pre-memory-v2", StringComparison.OrdinalIgnoreCase));
            string backup = Directory.GetDirectories(Path.Combine(root, "backups"))
                .First(d => d.Contains("pre-memory-v2", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(Path.Combine(backup, "library.json")));
            Assert.True(File.Exists(Path.Combine(backup, "memory", "memory.json")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static (string[] Ids, string[] Neighbors) Snapshot(GeometricMemoryIndex index)
    {
        string[] ids = index.Nodes.Select(n => n.Id).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] neighbors = index.Nodes
            .OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
            .SelectMany(n => n.Neighbors.Select(nb => n.Id + ">" + nb.NodeId + ":" + nb.Similarity.ToString("0.000")))
            .ToArray();
        return (ids, neighbors);
    }

    private static string FindMarkdown(string root, string itemId)
    {
        var store = new LibraryStore(root);
        return store.GetItemTextPath(store.ListProjects().Single(p => p.Items.Any(i => i.Id == itemId)).Id, itemId);
    }

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-mem-g2-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        GeometricMemoryStore.ResetSnapshotsForTests(root);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
