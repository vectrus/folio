using System.Diagnostics;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class GeometricMemoryBenchmarkTests
{
    [Fact]
    public void SyntheticGenerator_IsDeterministic()
    {
        string rootA = Path.Combine(Path.GetTempPath(), "Folio-mem-syn-a-" + Guid.NewGuid().ToString("N"));
        string rootB = Path.Combine(Path.GetTempPath(), "Folio-mem-syn-b-" + Guid.NewGuid().ToString("N"));
        try
        {
            var a = GeometricMemorySyntheticLibrary.Create(rootA, itemCount: 8);
            var b = GeometricMemorySyntheticLibrary.Create(rootB, itemCount: 8);
            var titlesA = a.ListProjects().Single().Items.Select(i => i.Title).ToArray();
            var titlesB = b.ListProjects().Single().Items.Select(i => i.Title).ToArray();
            Assert.Equal(titlesA, titlesB);
            string textA = a.ReadItemMarkdown(a.ListProjects().Single().Id, a.ListProjects().Single().Items[3].Id);
            string textB = b.ReadItemMarkdown(b.ListProjects().Single().Id, b.ListProjects().Single().Items[3].Id);
            Assert.Equal(textA, textB);
        }
        finally
        {
            TryDelete(rootA);
            TryDelete(rootB);
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void SyntheticLibrary_PrintsIndexAndQueryTimings()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("FOLIO_RUN_MEMORY_BENCHMARK"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        int itemCount = 200;
        if (int.TryParse(Environment.GetEnvironmentVariable("FOLIO_MEMORY_BENCHMARK_ITEMS"), out int parsed) &&
            parsed > 0)
        {
            itemCount = parsed;
        }

        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-bench-" + Guid.NewGuid().ToString("N"));
        try
        {
            var swCreate = Stopwatch.StartNew();
            var store = GeometricMemorySyntheticLibrary.Create(root, itemCount);
            swCreate.Stop();

            // Without this the "cold" load only returns the snapshot that is already in memory.
            GeometricMemoryStore.ResetSnapshotsForTests(root);
            var memory = GeometricMemoryStore.ForLibrary(store);
            var swLoad = Stopwatch.StartNew();
            var loaded = memory.Load();
            swLoad.Stop();

            var swQuery = Stopwatch.StartNew();
            var query = memory.Query(store, "battery cathode thermal cycle", maxCharacters: 8_000);
            swQuery.Stop();

            var swRebuild = Stopwatch.StartNew();
            memory.Rebuild(store);
            swRebuild.Stop();

            var project = store.ListProjects().Single();
            var extra = store.AddMarkdownItem(
                project.Id,
                "Synthetic extra",
                "# Extra\n\nbattery cathode thermal cycle electrolyte unique-extra-token",
                LibraryItemKind.Source);
            var swIndexOne = Stopwatch.StartNew();
            memory.IndexItem(project, extra, store.ReadItemMarkdown(project.Id, extra.Id));
            swIndexOne.Stop();

            var swEnsure = Stopwatch.StartNew();
            memory.EnsureCurrent(store);
            swEnsure.Stop();

            Assert.Equal(itemCount, loaded.NodeCount);
            Assert.NotNull(query);
            Console.WriteLine(
                $"MEMORY_BENCH items={itemCount} createMs={swCreate.Elapsed.TotalMilliseconds:0.0} " +
                $"loadMs={swLoad.Elapsed.TotalMilliseconds:0.0} queryMs={swQuery.Elapsed.TotalMilliseconds:0.0} " +
                $"rebuildMs={swRebuild.Elapsed.TotalMilliseconds:0.0} " +
                $"indexOneMs={swIndexOne.Elapsed.TotalMilliseconds:0.0} " +
                $"ensureMs={swEnsure.Elapsed.TotalMilliseconds:0.0}");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
