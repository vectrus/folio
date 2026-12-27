using System.Windows;
using Folio.App;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryG5Tests
{
    [Fact]
    public void MapAssets_AreLocalAndUseTextContent()
    {
        string mapDir = FindMapDir();
        Assert.True(File.Exists(Path.Combine(mapDir, "index.html")));
        Assert.True(File.Exists(Path.Combine(mapDir, "boot.js")));
        Assert.True(File.Exists(Path.Combine(mapDir, "map.js")));
        Assert.True(File.Exists(Path.Combine(mapDir, "three.module.min.js")));
        Assert.True(File.Exists(Path.Combine(mapDir, "LICENSE")));
        string html = File.ReadAllText(Path.Combine(mapDir, "index.html"));
        string js = File.ReadAllText(Path.Combine(mapDir, "map.js"));
        Assert.Contains("Content-Security-Policy", html);
        Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("textContent", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.Contains("boot.js", html);
        Assert.Contains("./map.js", File.ReadAllText(Path.Combine(mapDir, "boot.js")));
        Assert.Contains("./three.module.min.js", js);
        Assert.Contains("Hide from memory", html);
        Assert.Contains("textContent", js);
    }

    [Fact]
    public void StackedNearDuplicates_AreSeparatedForTheMap()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-g5-overlap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Dup");
            store.AddMarkdownItem(project.Id, "Copy 0", "Identical canal notes for map picking.", LibraryItemKind.Source);
            var memory = GeometricMemoryStore.ForLibrary(store);
            memory.Rebuild(store);
            var index = memory.Load();
            var clone = index.Nodes[0];
            for (int i = 1; i < 6; i++)
            {
                index.Nodes.Add(new GeometricMemoryNode
                {
                    Id = clone.Id + "-copy" + i,
                    ProjectId = clone.ProjectId,
                    ProjectName = clone.ProjectName,
                    ItemId = clone.ItemId + "-copy" + i,
                    Title = "Copy " + i,
                    Kind = clone.Kind,
                    Blurb = clone.Blurb,
                    Concepts = clone.Concepts.ToList(),
                    Tf = new Dictionary<string, double>(clone.Tf, StringComparer.Ordinal),
                    ContentHash = clone.ContentHash + "-" + i,
                    Neighbors = clone.Neighbors.ToList(),
                });
            }

            index.Idf = GeometricMemoryMath.ComputeIdf(index.Nodes);
            GeometricMemoryLayout.Apply(store, index);
            var first = index.Nodes
                .Select(n => (n.Id, n.X, n.Y, n.Z))
                .OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
            index.LayoutVersion = 0;
            GeometricMemoryLayout.Apply(store, index);
            var second = index.Nodes
                .Select(n => (n.Id, n.X, n.Y, n.Z))
                .OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Assert.Equal(6, first.Count);
            Assert.Equal(6, first.Select(n => $"{n.X:F5},{n.Y:F5},{n.Z:F5}").Distinct().Count());
            for (int i = 0; i < first.Count; i++)
            {
                Assert.Equal(first[i].X, second[i].X, 6);
                Assert.Equal(first[i].Y, second[i].Y, 6);
                Assert.Equal(first[i].Z, second[i].Z, 6);
            }
        }
        finally
        {
            GeometricMemoryStore.ResetSnapshotsForTests(root);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void GraphJson_KeepsHostileTitleAsPlainText()
    {
        var index = new GeometricMemoryIndex
        {
            Nodes =
            {
                new GeometricMemoryNode
                {
                    Id = "p/i",
                    Title = "<img src=x onerror=alert(1)>",
                    ProjectId = "p",
                    ProjectName = "Notes",
                    Kind = LibraryItemKind.Source,
                },
            },
        };

        index.Edges.Add(new GeometricMemoryEdge
        {
            FromId = "p/i",
            ToId = "p/i",
            Kind = GeometricEdgeKind.Similar,
            Score = 0.42,
            SharedTerms = { "canal" },
        });
        string json = MemoryMapPayload.BuildGraphJson(index);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("<img src=x onerror=alert(1)>", doc.RootElement.GetProperty("nodes")[0].GetProperty("title").GetString());
        Assert.DoesNotContain("&lt;img", json);
        Assert.Equal(1, doc.RootElement.GetProperty("edges").GetArrayLength());
        Assert.Equal("p/i", doc.RootElement.GetProperty("edges")[0].GetProperty("fromId").GetString());
        Assert.Contains("textContent", File.ReadAllText(Path.Combine(FindMapDir(), "map.js")));
    }

    [Fact]
    public void MapEvents_RejectUnknownIds()
    {
        var index = new GeometricMemoryIndex
        {
            Nodes = { new GeometricMemoryNode { Id = "p/i", Title = "Safe" } },
            Edges =
            {
                new GeometricMemoryEdge { FromId = "p/i", ToId = "p/i", Kind = GeometricEdgeKind.Similar, Score = 0.2 },
            },
        };

        Assert.False(MemoryMapPayload.TryReadEvent("""{"type":"selectNode","nodeId":"missing"}""", index, out _));
        Assert.True(MemoryMapPayload.TryReadEvent("""{"type":"selectNode","nodeId":"p/i"}""", index, out var ok));
        Assert.Equal("p/i", ok.NodeId);
        Assert.False(MemoryMapPayload.TryReadEvent("""{"type":"hideNode","nodeId":"missing"}""", index, out _));
        Assert.True(MemoryMapPayload.TryReadEvent("""{"type":"deleteNode","nodeId":"p/i"}""", index, out var del));
        Assert.Equal("p/i", del.NodeId);
        Assert.False(MemoryMapPayload.IsAllowedNavigation("https://example.com/"));
        Assert.True(MemoryMapPayload.IsAllowedNavigation("https://folio-memory.local/index.html"));
    }

    [Fact]
    public void MemoryWindow_ConstructsWithoutCreatingWebView()
    {
        RunSta(() =>
        {
            string root = Path.Combine(Path.GetTempPath(), "Folio-mem-g5-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new LibraryStore(root);
                store.EnsureInitialized();
                var window = new MemoryWindow((_, _) => { }, store);
                window.Close();
            }
            finally
            {
                GeometricMemoryStore.ResetSnapshotsForTests(root);
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        });
    }

    private static string FindMapDir()
    {
        string output = Path.Combine(AppContext.BaseDirectory, "Assets", "memory-map");
        if (Directory.Exists(output))
        {
            return output;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Folio.App", "Assets", "memory-map"));
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw error;
        }
    }
}
