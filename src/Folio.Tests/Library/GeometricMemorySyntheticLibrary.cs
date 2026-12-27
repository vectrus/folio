using Folio.App.Library;

namespace Folio.Tests.Library;

/// <summary>
/// Deterministic synthetic library for memory timings. The seed is fixed so
/// later milestones can compare against the same corpus.
/// </summary>
internal static class GeometricMemorySyntheticLibrary
{
    public const int DefaultSeed = 20261226;

    private static readonly string[] Subjects =
    [
        "battery cathode thermal cycle electrolyte",
        "sourdough starter flour crumb oven",
        "warmtepomp isolatie rendement aanvoer",
        "roman road milestone fort rampart",
        "exoplanet transit spectrum orbital",
        "vaccine antibody booster antigen",
        "async task cancellation continuation",
        "dijk polder gemaal stormvloed",
        "compost mulch soil nitrogen",
        "inflation wages interest demand",
        "bicycle tire draft cadence",
        "photosynthesis chlorophyll sugar oxygen",
    ];

    public static LibraryStore Create(string root, int itemCount, int seed = DefaultSeed, int charsPerItem = 900)
    {
        var store = new LibraryStore(root);
        var project = store.CreateProject("Synthetic");
        var rng = new Random(seed);
        for (int i = 0; i < itemCount; i++)
        {
            string subject = Subjects[i % Subjects.Length];
            string extra = Subjects[rng.Next(Subjects.Length)];
            var body = new System.Text.StringBuilder();
            body.AppendLine($"# Synthetic item {i:0000}");
            body.AppendLine();
            body.AppendLine($"Subject terms: {subject}.");
            body.AppendLine($"Secondary terms: {extra}.");
            while (body.Length < charsPerItem)
            {
                body.Append(" token");
                body.Append(rng.Next(1000, 9999));
                body.Append(' ');
                body.Append(subject);
                body.Append('.');
            }

            store.AddMarkdownItem(
                project.Id,
                $"Synthetic {i:0000}",
                body.ToString(),
                LibraryItemKind.Source);
        }

        return store;
    }
}
