using System.Globalization;
using Folio.App.Library;
using Xunit.Abstractions;

namespace Folio.Tests.Library;

public class GeometricMemoryTimeEvalTests(ITestOutputHelper output)
{
    [Fact]
    public void TimeEval_ReportsWhatMemoryDoesWithChange()
    {
        WithRoot(root =>
        {
            var store = GeometricMemoryTimeEvalSet.BuildTimeLibrary(root);
            var result = GeometricMemoryTimeEvalSet.MeasureTime(store, GeometricMemoryStore.ForLibrary(store));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MEMORY_TIME currentFound={result.CurrentFound:0.000} subjectMrr={result.SubjectMrr:0.000} currentAboveOutdated={result.CurrentAboveOutdated:0.000} irrelevantHits={result.IrrelevantHitShare:0.000} nothingFound={result.NothingFoundWhenUnanswerable:0.000}"));
            Assert.True(result.CurrentFound >= 0.9, "current note missing from the top 5");
            Assert.True(result.SubjectMrr >= 0.95, "the right subject is no longer first");
            Assert.True(result.IrrelevantHitShare <= 0.40, "too many irrelevant hits");
            Assert.Equal(1.0, result.NothingFoundWhenUnanswerable);
        });
    }

    [Fact]
    public void ShortQueryEval_PutsTheRightDocumentFirst()
    {
        WithRoot(root =>
        {
            var library = GeometricMemoryTimeEvalSet.BuildLengthLibrary(root);
            double share = GeometricMemoryTimeEvalSet.MeasureShortQueries(library, GeometricMemoryStore.ForLibrary(library.Store));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MEMORY_SHORT queries={library.Queries.Count} rightFirst={share:0.000}"));
            Assert.True(share >= 0.90, "short questions no longer put the right document first");
        });
    }

    internal static void WithRoot(Action<string> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-mem-time-" + Guid.NewGuid().ToString("N"));
        try
        {
            action(root);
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
}
