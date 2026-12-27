using System.Globalization;

namespace Folio.App.Library;

/// <summary>What the library knows about an item over time. Read fresh for each query, never stored in the index.</summary>
internal sealed record GeometricMemoryItemFacts(
    string NodeId,
    string Title,
    DateTimeOffset Added,
    DateTimeOffset? Changed,
    string? ReplacedByItemId,
    ArticlePublication? Publication = null)
{
    /// <summary>When the text last became what it is now, as far as Folio knows.</summary>
    public DateTimeOffset Latest => Changed ?? Publication?.Date ?? Added;
}

internal static class GeometricMemoryTime
{
    /// <summary>Items at least this alike are taken to be about the same subject.</summary>
    public const double SameSubject = 0.35;

    /// <summary>Items imported together differ by minutes, and that says nothing.</summary>
    public static readonly TimeSpan MinDifference = TimeSpan.FromDays(1);

    public const string PromptNote =
        "Dates say when an item was added or changed in Folio, not when its text was written, except for published posts. Newer does not mean right.";

    public static string Day(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>"added 2025-02-03, changed 2026-01-05"</summary>
    public static string Label(GeometricMemoryItemFacts facts) =>
        facts.Publication is { } publication
            ? "published " + Day(publication.Date)
            : facts.Changed is { } changed && Day(changed) != Day(facts.Added)
            ? $"added {Day(facts.Added)}, changed {Day(changed)}"
            : "added " + Day(facts.Added);

    /// <summary>The facts as the projects record them, for callers that did not just query memory.</summary>
    public static Dictionary<string, GeometricMemoryItemFacts> FactsOf(IEnumerable<LibraryProject> projects)
    {
        var facts = new Dictionary<string, GeometricMemoryItemFacts>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
        {
            foreach (var item in project.Items.Where(i => !i.IsLink && !i.IsCompanionCopy))
            {
                facts[item.Id] = new GeometricMemoryItemFacts(
                    GeometricMemoryMath.NodeId(project.Id, item.Id),
                    item.Title,
                    item.CreatedUtc,
                    item.ChangedUtc,
                    item.ReplacedByItemId,
                    item.Publication);
            }
        }

        return facts;
    }

    /// <summary>
    /// The item that takes the place of this one, following "A replaced by B replaced by C" to the end.
    /// Null when there is no mark, or when the replacing item no longer exists.
    /// </summary>
    public static (string ItemId, GeometricMemoryItemFacts Facts)? CurrentFor(
        IReadOnlyDictionary<string, GeometricMemoryItemFacts> facts,
        string itemId)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { itemId };
        (string, GeometricMemoryItemFacts)? current = null;
        string? next = facts.TryGetValue(itemId, out var own) ? own.ReplacedByItemId : null;
        while (next is not null && seen.Add(next) && facts.TryGetValue(next, out var found))
        {
            current = (next, found);
            next = found.ReplacedByItemId;
        }

        return current;
    }
}
