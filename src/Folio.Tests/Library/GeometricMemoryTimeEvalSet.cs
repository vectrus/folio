using System.Text;
using Folio.App.Library;

namespace Folio.Tests.Library;

/// <summary>
/// Harder retrieval cases than <see cref="GeometricMemoryEvalSet"/>: facts that change over time, queries
/// without an answer, and short queries against documents of very different length. All text is original.
/// </summary>
internal static class GeometricMemoryTimeEvalSet
{
    /// <summary>Notes from one invented studio. <see cref="BuildTimeLibrary"/> gives each item its date.</summary>
    public static IReadOnlyList<DatedNote> Notes { get; } =
    [
        // A lasting preference with one exception.
        new("mail-style", "2025-02-03", "Studio mail style",
            "Client mails stay concise: two short paragraphs and one clear question. No attachments in the first mail."),
        new("grant-exception", "2025-09-12", "Grant proposal for the museum",
            "The museum grant proposal is the exception: write it long and detailed, with a budget table and a full method section."),

        // A real change.
        new("office-old", "2024-04-10", "Office address",
            "The studio office is in Utrecht, on the Oudegracht. Visitors ring the lower bell. The office address goes on every invoice."),
        new("office-new", "2026-06-01", "Moving the studio",
            "The studio office moved to Delft, beside the station. Use this office address on every invoice from June."),
        new("rate-old", "2024-01-08", "Hourly rate",
            "The hourly rate for workshops is 85 euro, travel included. Invoice workshops at this hourly rate."),
        new("rate-new", "2026-01-05", "Rates for this year",
            "The hourly rate for workshops is now 110 euro. Travel is a separate line on the invoice."),
        new("backup-oud", "2024-11-02", "Back-up van het archief",
            "De back-up van het archief staat op een externe schijf in de kast. Elke vrijdag wordt de schijf verwisseld."),
        new("backup-nieuw", "2026-03-15", "Archief naar de server",
            "De back-up van het archief draait nu elke nacht naar de server in de kelder. De externe schijf is niet meer in gebruik."),

        // Gradual change.
        new("run-spring", "2026-03-20", "Running log spring",
            "Running log: five kilometres twice a week, slow pace, knee feels fine."),
        new("run-summer", "2026-07-18", "Running log summer",
            "Running log: ten kilometres twice a week, steady pace, new shoes."),
        new("run-autumn", "2026-10-30", "Running log autumn",
            "Running log: sixteen kilometres on Sunday, half marathon planned for spring."),

        // A dormant project that resumes.
        new("kite-start", "2023-08-14", "Kite photography rig",
            "The kite photography rig hangs a small camera from the line with a pendulum mount. Wind above five beaufort shakes the pictures."),
        new("kite-resume", "2026-09-22", "Kite rig again",
            "Picked up the kite photography project again. The pendulum mount stays; the camera is lighter and shoots every two seconds."),

        // Ordinary neighbours that share everyday words.
        new("invoice-howto", "2025-05-19", "Sending an invoice",
            "Number the invoice, name the client, add the tax line, and mail it within a week after the work is done."),
        new("museum-visit", "2025-11-08", "Museum visit",
            "Visited the maritime museum. The ship models are lit from below, which makes the rigging readable."),
        new("schijf-remmen", "2025-06-21", "Remschijf vervangen",
            "De remschijf van de bus is versleten. De garage vervangt de schijf en de blokken op vrijdag."),
        new("server-dinner", "2025-12-12", "Dinner service",
            "The server explained the menu twice. Dinner for eight, one vegetarian, paid by the studio."),
    ];

    public static IReadOnlyList<TimeQuery> TimeQueries { get; } =
    [
        new("studio office address for the invoice", "office-new", "office-old"),
        new("hourly rate workshops", "rate-new", "rate-old"),
        new("back-up archief schijf server", "backup-nieuw", "backup-oud"),
        new("running log kilometres pace", "run-autumn", "run-spring"),
        new("kite photography camera mount", "kite-resume", "kite-start"),
        new("client mails concise paragraphs", "mail-style", null),
        new("museum grant proposal budget", "grant-exception", null),
        new("remschijf bus garage", "schijf-remmen", null),
        new("vegetarian dinner menu", "server-dinner", null),
        new("ship models rigging", "museum-visit", null),
    ];

    /// <summary>
    /// Nothing in <see cref="Notes"/> answers these. Several share one everyday word with a note on purpose.
    /// </summary>
    public static IReadOnlyList<string> UnanswerableQueries { get; } =
    [
        "falconry glove leather tanning",
        "opera libretto translation Verdi",
        "beekeeping hive winter feeding",
        "chess opening theory for the small club camera",
        "glacier retreat measurement in the Alps, summer campaign",
        "violin varnish recipe, slow drying",
        "bijen houden in de winter",
        "tax treaty between Norway and Chile",
    ];

    /// <summary>Folio offers no way to change a date, so the test writes it in the project file.</summary>
    public static void SetAdded(LibraryStore store, string projectId, string itemId, string date)
    {
        string path = Path.Combine(store.GetProjectDirectory(projectId), "project.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["Items"]!.AsArray().First(i => (string?)i!["Id"] == itemId)!["CreatedUtc"] = date + "T12:00:00+00:00";
        File.WriteAllText(path, json.ToJsonString());
    }

    public static LibraryStore BuildTimeLibrary(string root)
    {
        var store = new LibraryStore(root);
        var project = store.CreateProject("Studio");
        foreach (var note in Notes)
        {
            var item = store.AddMarkdownItem(project.Id, note.Title, note.Text, LibraryItemKind.Note);
            SetAdded(store, project.Id, item.Id, note.Date);
        }

        return store;
    }

    public static TimeEvalResult MeasureTime(LibraryStore store, GeometricMemoryStore memory)
    {
        var idByTitle = Notes.ToDictionary(n => n.Title, n => n.Id, StringComparer.Ordinal);
        int found = 0, pairs = 0, currentFirst = 0, hits = 0, irrelevant = 0;
        double reciprocal = 0;
        foreach (var query in TimeQueries)
        {
            var ranked = memory.Query(store, query.Text, 12_000, topK: 5).Hits
                .Select(h => idByTitle[h.Node.Title]).ToList();
            int rank = ranked.IndexOf(query.Current);
            found += rank >= 0 ? 1 : 0;
            hits += ranked.Count;
            irrelevant += ranked.Count(id => id != query.Current && !SameThread(id, query.Current));

            int bestInThread = ranked.FindIndex(id => SameThread(id, query.Current));
            reciprocal += bestInThread < 0 ? 0 : 1.0 / (bestInThread + 1);
            if (query.Outdated is not null)
            {
                pairs++;
                int old = ranked.IndexOf(query.Outdated);
                currentFirst += rank >= 0 && (old < 0 || rank < old) ? 1 : 0;
            }
        }

        int empty = UnanswerableQueries.Count(q => memory.Query(store, q, 12_000, topK: 5).Hits.Count == 0);
        return new TimeEvalResult(
            found / (double)TimeQueries.Count,
            reciprocal / TimeQueries.Count,
            currentFirst / (double)pairs,
            hits == 0 ? 0 : irrelevant / (double)hits,
            empty / (double)UnanswerableQueries.Count);
    }

    private static bool SameThread(string a, string b) =>
        string.Equals(a.Split('-')[0], b.Split('-')[0], StringComparison.Ordinal);

    /// <summary>
    /// Ten documents from 1 to 120 passages in an invented language. Documents share a common vocabulary and,
    /// in pairs, a topic, so length and shared words can mislead a ranking. The seed is fixed.
    /// </summary>
    public static LengthLibrary BuildLengthLibrary(string root, int seed = 20261227)
    {
        var rng = new Random(seed);
        var used = new HashSet<string>(StringComparer.Ordinal);
        string Word()
        {
            while (true)
            {
                var sb = new StringBuilder();
                int syllables = 2 + rng.Next(3);
                for (int i = 0; i < syllables; i++)
                {
                    sb.Append("bdfgklmnprstvz"[rng.Next(14)]).Append("aeiou"[rng.Next(5)]);
                }

                string word = sb.ToString() + "k";
                if (used.Add(word))
                {
                    return word;
                }
            }
        }

        string[] Words(int n) => Enumerable.Range(0, n).Select(_ => Word()).ToArray();
        string Pick(string[] words) => words[(int)(words.Length * Math.Pow(rng.NextDouble(), 2.0))];

        string[] common = Words(700);
        string[][] topics = Enumerable.Range(0, 5).Select(_ => Words(160)).ToArray();
        int[] sizes = [1, 2, 3, 5, 8, 12, 20, 40, 80, 120];
        var store = new LibraryStore(root);
        var project = store.CreateProject("Lengths");
        var passages = new List<(string Title, string[] Words)>();
        for (int d = 0; d < sizes.Length; d++)
        {
            string title = "Document " + (char)('A' + d);
            string[] own = Words(20 + (sizes[d] * 4));
            var body = new StringBuilder();
            for (int p = 0; p < sizes[d]; p++)
            {
                var words = new List<string>();
                int length = 60 + rng.Next(100);
                for (int w = 0; w < length; w++)
                {
                    double roll = rng.NextDouble();
                    words.Add(roll < 0.6 ? Pick(common) : roll < 0.9 ? Pick(topics[d % topics.Length]) : Pick(own));
                }

                passages.Add((title, words.ToArray()));
                body.AppendLine("## Part " + (p + 1)).AppendLine().AppendLine(string.Join(' ', words) + ".").AppendLine();
            }

            store.AddMarkdownItem(project.Id, title, body.ToString(), LibraryItemKind.Source);
        }

        // Three words that occur together in one passage and in at least two others somewhere.
        var df = passages.SelectMany(p => p.Words.Distinct()).GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var queries = new List<(string Text, string Title)>();
        foreach (var group in passages.GroupBy(p => p.Title))
        {
            var pool = group.ToList();
            for (int i = 0; i < 12; i++)
            {
                var source = pool[rng.Next(pool.Count)];
                var words = source.Words.Distinct().Where(w => df[w] >= 3).OrderBy(_ => rng.Next()).Take(3).ToArray();
                if (words.Length == 3)
                {
                    queries.Add((string.Join(' ', words), group.Key));
                }
            }
        }

        return new LengthLibrary(store, queries, passages);
    }

    /// <summary>
    /// Share of short queries for which a returned first document really holds all three words together.
    /// Several documents can qualify, so this counts any of them as right.
    /// </summary>
    public static double MeasureShortQueries(LengthLibrary library, GeometricMemoryStore memory)
    {
        var sets = library.Passages.Select(p => (p.Title, Set: p.Words.ToHashSet(StringComparer.Ordinal))).ToList();
        int right = 0;
        foreach (var query in library.Queries)
        {
            string[] words = query.Text.Split(' ');
            string? first = memory.Query(library.Store, query.Text, 8_000, topK: 5).Hits.FirstOrDefault()?.Node.Title;
            right += sets.Any(s => s.Title == first && words.All(s.Set.Contains)) ? 1 : 0;
        }

        return right / (double)library.Queries.Count;
    }
}

internal sealed record DatedNote(string Id, string Date, string Title, string Text);

internal sealed record TimeQuery(string Text, string Current, string? Outdated);

internal sealed record TimeEvalResult(
    double CurrentFound,
    double SubjectMrr,
    double CurrentAboveOutdated,
    double IrrelevantHitShare,
    double NothingFoundWhenUnanswerable);

internal sealed record LengthLibrary(
    LibraryStore Store,
    IReadOnlyList<(string Text, string Title)> Queries,
    IReadOnlyList<(string Title, string[] Words)> Passages);
