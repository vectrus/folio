using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG4Tests
{
    [Fact]
    public void Layout_IsNotConfinedToCircleOrSphere()
    {
        string root = NewRoot();
        try
        {
            var store = GeometricMemoryRetrievalEval.BuildEvalLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var index = memory.Load();

            var radii = index.Nodes
                .Select(n => Math.Sqrt((n.X * n.X) + (n.Y * n.Y) + (n.Z * n.Z)))
                .ToList();
            Assert.True(radii.Max() - radii.Min() > 0.05, "Layout radii collapsed to a shell.");
            Assert.Contains(index.Nodes, n => Math.Abs(n.Z) > 1e-4);
            Assert.False(GeometricMemoryLayout.HasNaN(index));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void SameLibrary_GivesSameLayoutTwice()
    {
        string root = NewRoot();
        try
        {
            var store = GeometricMemoryRetrievalEval.BuildEvalLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.Rebuild(store);
            memory.ComputeLayout(store);
            var first = Snapshot(memory.Load());

            memory.Rebuild(store);
            memory.ComputeLayout(store);
            var second = Snapshot(memory.Load());

            Assert.Equal(first.Count, second.Count);
            foreach (var pair in first)
            {
                Assert.True(second.TryGetValue(pair.Key, out var other));
                Assert.Equal(pair.Value.X, other.X, 6);
                Assert.Equal(pair.Value.Y, other.Y, 6);
                Assert.Equal(pair.Value.Z, other.Z, 6);
            }
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void NeighborPreservation_BeatsLegacyProjection()
    {
        string root = NewRoot();
        try
        {
            var store = GeometricMemoryRetrievalEval.BuildEvalLibrary(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var index = memory.Load();
            double honest = GeometricMemoryLayout.NeighborPreservation(index, useLegacyProjection: false);
            double legacy = GeometricMemoryLayout.NeighborPreservation(index, useLegacyProjection: true);
            Console.WriteLine($"MEMORY_LAYOUT neighborPreservation honest={honest:0.000} legacy={legacy:0.000}");
            Assert.True(honest > legacy, $"Honest {honest:0.000} did not beat legacy {legacy:0.000}.");
            Assert.True(honest >= legacy + 0.04, $"Honest {honest:0.000} did not clearly beat legacy {legacy:0.000}.");
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void AddingOneItem_LeavesMostNodesNearOldPositions()
    {
        string root = NewRoot();
        try
        {
            var store = GeometricMemorySyntheticLibrary.Create(root, 200);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var before = Snapshot(memory.Load());

            var project = store.ListProjects().Single();
            store.AddMarkdownItem(
                project.Id,
                "Extra battery note",
                "battery cathode thermal cycle electrolyte extra laboratory note",
                LibraryItemKind.Note);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var after = memory.Load();

            int stable = 0;
            foreach (var node in after.Nodes)
            {
                if (!before.TryGetValue(node.Id, out var old))
                {
                    continue;
                }

                double dx = node.X - old.X;
                double dy = node.Y - old.Y;
                double dz = node.Z - old.Z;
                if (Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) < 0.18)
                {
                    stable++;
                }
            }

            Assert.True(stable >= (int)(before.Count * 0.8), $"Only {stable} of {before.Count} nodes stayed near their old position.");
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void SimilarityEdges_HaveScoreAndSharedTerms_DerivedEdgesMatchLibrary()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Layout");
            var source = store.AddMarkdownItem(
                project.Id,
                "LFP chemistry",
                "Lithium iron phosphate cathode thermal stability and cycle life.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                project.Id,
                "LFP pack",
                "Lithium iron phosphate pack design thermal stability cooling.",
                LibraryItemKind.Source);
            var summary = store.AddMarkdownItem(
                project.Id,
                "LFP summary",
                "Summary of lithium iron phosphate thermal stability.",
                LibraryItemKind.Research,
                derivedFromItemIds: new[] { source.Id });

            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var index = memory.Load();

            var similar = index.Edges.Where(e => e.Kind == GeometricEdgeKind.Similar).ToList();
            Assert.NotEmpty(similar);
            Assert.All(similar, edge =>
            {
                Assert.True(edge.Score >= GeometricMemoryLayout.SimilarThreshold);
                Assert.NotEmpty(edge.SharedTerms);
            });

            string summaryId = GeometricMemoryMath.NodeId(project.Id, summary.Id);
            string sourceId = GeometricMemoryMath.NodeId(project.Id, source.Id);
            Assert.Contains(index.Edges, e =>
                e.Kind == GeometricEdgeKind.DerivedFrom &&
                string.Equals(e.FromId, summaryId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.ToId, sourceId, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void TinyAndIdenticalLibraries_HaveNoNaN()
    {
        foreach (int count in new[] { 0, 1, 2, 3 })
        {
            string root = NewRoot();
            try
            {
                var store = new LibraryStore(root);
                store.EnsureInitialized();
                if (count > 0)
                {
                    var project = store.CreateProject("Tiny");
                    for (int i = 0; i < count; i++)
                    {
                        store.AddMarkdownItem(
                            project.Id,
                            "Item " + i,
                            "unique subject token" + i + " canal water " + i,
                            LibraryItemKind.Source);
                    }
                }

                var memory = GeometricMemoryStore.ForLibrary(store);
                memory.EnsureCurrent(store);
                memory.ComputeLayout(store);
                Assert.False(GeometricMemoryLayout.HasNaN(memory.Load()));
            }
            finally
            {
                TryDelete(root);
            }
        }

        string identicalRoot = NewRoot();
        try
        {
            var store = new LibraryStore(identicalRoot);
            var project = store.CreateProject("Dup");
            const string body = "Identical canal notes for layout stability.";
            store.AddMarkdownItem(project.Id, "One", body, LibraryItemKind.Source);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.Rebuild(store);
            var index = memory.Load();
            var clone = index.Nodes[0];
            index.Nodes.Add(new GeometricMemoryNode
            {
                Id = clone.Id + "-copy",
                ProjectId = clone.ProjectId,
                ProjectName = clone.ProjectName,
                ItemId = clone.ItemId + "-copy",
                Title = "Two",
                Kind = clone.Kind,
                Blurb = clone.Blurb,
                Concepts = clone.Concepts.ToList(),
                Tf = new Dictionary<string, double>(clone.Tf, StringComparer.Ordinal),
                ContentHash = clone.ContentHash,
                Neighbors = clone.Neighbors.ToList(),
            });
            index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
            GeometricMemoryLayout.Apply(store, index);
            Assert.Equal(2, index.Nodes.Count);
            Assert.False(GeometricMemoryLayout.HasNaN(index));
            Assert.Contains(index.Edges, e => e.Kind == GeometricEdgeKind.Linked);
        }
        finally
        {
            TryDelete(identicalRoot);
        }
    }

    [Fact]
    public void QueryAndBrief_OmitMapCoordinates()
    {
        string root = NewRoot();
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Prompt");
            store.AddMarkdownItem(project.Id, "Pack", "Lithium iron phosphate pack thermal notes.", LibraryItemKind.Source);
            store.AddMarkdownItem(project.Id, "Cell", "Lithium iron phosphate cell thermal notes.", LibraryItemKind.Source);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.EnsureCurrent(store);
            memory.ComputeLayout(store);
            var query = memory.Query(store, "lithium iron phosphate thermal", maxCharacters: 4_000);
            Assert.DoesNotContain("map:", query.Markdown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("map:", File.ReadAllText(memory.BriefPath), StringComparison.OrdinalIgnoreCase);
            Assert.All(memory.Load().Nodes, n => Assert.DoesNotContain("(", n.DisplayLabel));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static Dictionary<string, (double X, double Y, double Z)> Snapshot(GeometricMemoryIndex index) =>
        index.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y, n.Z), StringComparer.OrdinalIgnoreCase);

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "Folio-mem-g4-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        GeometricMemoryStore.ResetSnapshotsForTests(root);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
