using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Folio.App.Library;

internal enum MemoryDreamKind
{
    NearDuplicate,
    Empty,
    WebShopText,
    Replaced,
}

/// <summary>One thing the dream suggests to hide from memory. Nothing happens until a person accepts it.</summary>
internal sealed record MemoryDreamSuggestion(
    MemoryDreamKind Kind,
    string NodeId,
    string ProjectId,
    string ItemId,
    string Title,
    string ContentHash,
    string Reason,
    string? KeptNodeId = null,
    string? KeptProjectId = null,
    string? KeptItemId = null,
    string? KeptContentHash = null)
{
    /// <summary>Changed text gives a new key, so "never suggest again" holds for this version only.</summary>
    public string Key => string.Join('|', Kind, NodeId, ContentHash, KeptNodeId, KeptContentHash);
}

/// <summary>Something worth knowing that is not garbage, so there is nothing to accept.</summary>
internal sealed record MemoryDreamNote(string Section, string Text, IReadOnlyList<string> NodeIds);

internal sealed class MemoryDreamReport
{
    public IReadOnlyList<MemoryDreamSuggestion> Suggestions { get; init; } = [];
    public IReadOnlyList<MemoryDreamNote> Notes { get; init; } = [];
    public int ItemCount { get; init; }

    /// <summary>Questions memory could answer, and still can when every suggestion is accepted.</summary>
    public int TestQuestions { get; init; }

    /// <summary>Suggestions left out because the self-test got worse with them.</summary>
    public int DroppedBySelfTest { get; init; }
}

/// <summary>
/// Examines memory while Folio does nothing else and proposes what to clean up. It works on its own
/// snapshot: it writes no file, calls no model, and uses no network.
/// </summary>
internal static class MemoryDreamer
{
    public const double NearDuplicateScore = GeometricMemoryAnalyzer.NearDuplicateScore;
    public const double WebShopShare = 0.4;
    public const int WebShopMinDistinct = 5;
    private const double CandidateSimilarity = 0.4;
    private const int MaxTestedItems = 120;
    private const int SelfTestTopK = 5;
    private const int MaxSelfTestRounds = 3;

    public const string StandsAlone = "Stands alone";
    public const string LooksAlike = "Alike, but not the same";
    public const string Unreadable = "Could not be read";

    private static readonly Regex WordRegex = new(@"[\p{L}\p{N}]+(?:[.,:/\-][\p{L}\p{N}]+)*", RegexOptions.Compiled);
    private static readonly Regex SentenceBreak = new(@"(?<=[.!?])\s+|\n+", RegexOptions.Compiled);

    private static readonly HashSet<string> Negations = new(StringComparer.Ordinal)
    {
        "not", "no", "never", "without", "none", "cannot", "niet", "geen", "nooit", "zonder", "niets",
    };

    public static MemoryDreamReport Dream(
        LibraryStore library,
        GeometricMemoryStore memory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(memory);
        var index = GeometricMemoryStore.BuildSnapshot(library, cancellationToken);
        var projects = library.ListProjects().ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var bodies = ReadBodies(library, index, cancellationToken);
        var never = MemoryDreamDecisions.Load(memory);
        var notes = new List<MemoryDreamNote>();

        var suggestions = FindEmptyAndWebShop(index, bodies);
        var alreadySuggested = suggestions.Select(s => s.NodeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        suggestions.AddRange(FindReplaced(index, projects, bodies, alreadySuggested));
        alreadySuggested.UnionWith(suggestions.Select(s => s.NodeId));
        suggestions.AddRange(FindNearDuplicates(index, projects, bodies, alreadySuggested, notes, cancellationToken));
        suggestions.RemoveAll(s => never.Contains(s.Key) || IsProtected(projects, s.ProjectId, s.ItemId));

        AddOtherNotes(index, bodies, suggestions, notes);
        var test = SelfTest(library, memory, index, bodies, suggestions, cancellationToken);
        return new MemoryDreamReport
        {
            Suggestions = suggestions,
            Notes = notes,
            ItemCount = index.NodeCount,
            TestQuestions = test.Questions,
            DroppedBySelfTest = test.Dropped,
        };
    }

    /// <summary>
    /// Hides the item, unless it or the item that stays has changed since the dream. Returns null when it
    /// is hidden, or the reason why nothing was done.
    /// </summary>
    public static string? Accept(LibraryStore library, MemoryDreamSuggestion suggestion)
    {
        if (!Unchanged(library, suggestion.ProjectId, suggestion.ItemId, suggestion.ContentHash))
        {
            return $"\"{suggestion.Title}\" has changed since this dream, so it was left alone.";
        }

        if (suggestion.KeptItemId is not null &&
            !Unchanged(library, suggestion.KeptProjectId!, suggestion.KeptItemId, suggestion.KeptContentHash!))
        {
            return suggestion.Kind == MemoryDreamKind.Replaced
                ? $"The newer item for \"{suggestion.Title}\" has changed or is gone, so this one was left alone."
                : $"The other copy of \"{suggestion.Title}\" has changed or is gone, so this one was left alone.";
        }

        if (suggestion.Kind == MemoryDreamKind.Replaced &&
            !string.Equals(
                GeometricMemoryTime.CurrentFor(GeometricMemoryTime.FactsOf(library.ListProjects()), suggestion.ItemId)?.ItemId,
                suggestion.KeptItemId,
                StringComparison.OrdinalIgnoreCase))
        {
            return $"\"{suggestion.Title}\" is no longer marked as replaced by the same item, so it was left alone.";
        }

        library.HideFromMemory(suggestion.ProjectId, suggestion.ItemId);
        return null;
    }

    public static void Undo(LibraryStore library, MemoryDreamSuggestion suggestion) =>
        library.RestoreToMemory(suggestion.ProjectId, suggestion.ItemId);

    private static bool Unchanged(LibraryStore library, string projectId, string itemId, string contentHash)
    {
        var item = library.GetProject(projectId)?.Items.FirstOrDefault(i =>
            string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (item is null || item.HiddenFromMemory)
        {
            return false;
        }

        try
        {
            return string.Equals(
                LibraryContentIdentity.Hash(library.ReadItemMarkdown(projectId, itemId)),
                contentHash,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>An item the author put in focus, or published, is in use whatever its text looks like.</summary>
    private static bool IsProtected(
        IReadOnlyDictionary<string, LibraryProject> projects,
        string projectId,
        string itemId)
    {
        if (!projects.TryGetValue(projectId, out var project))
        {
            return true;
        }

        return project.FocusItemIds.Contains(itemId, StringComparer.OrdinalIgnoreCase) ||
               project.Items.Any(i => i.Publication is not null &&
                                      string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, string> ReadBodies(
        LibraryStore library,
        GeometricMemoryIndex index,
        CancellationToken cancellationToken)
    {
        var bodies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in index.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string body = library.ReadItemMarkdown(node.ProjectId, node.ItemId);

                // A text that changed since the snapshot is not judged in this dream.
                if (string.Equals(LibraryContentIdentity.Hash(body), node.ContentHash, StringComparison.OrdinalIgnoreCase))
                {
                    bodies[node.Id] = GeometricMemoryPassages.Normalize(body);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // It may be open elsewhere for a moment. Leave it out.
            }
        }

        return bodies;
    }

    private static List<MemoryDreamSuggestion> FindEmptyAndWebShop(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, string> bodies)
    {
        var found = new List<MemoryDreamSuggestion>();
        foreach (var node in Ordered(index))
        {
            if (!bodies.TryGetValue(node.Id, out string? body))
            {
                continue;
            }

            // A note with only a phone number has no search terms, but it is not empty.
            if (!body.Any(char.IsLetterOrDigit))
            {
                found.Add(Suggest(MemoryDreamKind.Empty, node, "There is no text in it."));
                continue;
            }

            var (share, distinct) = GeometricMemoryMath.BoilerplateShare(body);
            if (node.Kind == LibraryItemKind.Source && share >= WebShopShare && distinct >= WebShopMinDistinct)
            {
                found.Add(Suggest(
                    MemoryDreamKind.WebShopText,
                    node,
                    $"{share * 100:0}% of its words are web-shop or menu text, such as cart, login, and checkout."));
            }
        }

        return found;
    }

    /// <summary>
    /// Items the user marked as replaced. Only when the current item is in memory too, and only within
    /// what may be compared: otherwise other sessions would lose the old text and get nothing for it.
    /// </summary>
    private static List<MemoryDreamSuggestion> FindReplaced(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, LibraryProject> projects,
        IReadOnlyDictionary<string, string> bodies,
        HashSet<string> alreadySuggested)
    {
        var byId = index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        var facts = GeometricMemoryTime.FactsOf(projects.Values);
        var found = new List<MemoryDreamSuggestion>();
        foreach (var node in Ordered(index))
        {
            if (alreadySuggested.Contains(node.Id) ||
                !bodies.TryGetValue(node.Id, out string? body) ||
                GeometricMemoryTime.CurrentFor(facts, node.ItemId) is not { } current ||
                !byId.TryGetValue(current.Facts.NodeId, out var newer) ||
                alreadySuggested.Contains(newer.Id) ||
                !bodies.TryGetValue(newer.Id, out string? newerBody) ||
                !MayCompare(projects, node.ProjectId, newer.ProjectId))
            {
                continue;
            }

            int only = SentencesOnlyIn(body, newerBody);
            string difference = only switch
            {
                0 => "Every sentence is also in the newer one.",
                1 => "1 sentence is not in the newer one word for word.",
                _ => $"{only} sentences are not in the newer one word for word.",
            };
            found.Add(Suggest(
                MemoryDreamKind.Replaced,
                node,
                $"You marked it as replaced by \"{newer.Title}\" ({GeometricMemoryTime.Label(current.Facts)}), which stays. {difference}") with
            {
                KeptNodeId = newer.Id,
                KeptProjectId = newer.ProjectId,
                KeptItemId = newer.ItemId,
                KeptContentHash = newer.ContentHash,
            });
        }

        return found;
    }

    private static List<MemoryDreamSuggestion> FindNearDuplicates(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, LibraryProject> projects,
        IReadOnlyDictionary<string, string> bodies,
        HashSet<string> alreadySuggested,
        List<MemoryDreamNote> notes,
        CancellationToken cancellationToken)
    {
        var byId = index.Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        var pairs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        void AddPair(string a, string b)
        {
            if (!pairs.TryGetValue(a, out var set))
            {
                pairs[a] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            set.Add(b);
        }

        // Neighbours already share terms, so this does not compare every item with every other one.
        foreach (var node in index.Nodes)
        {
            foreach (var neighbor in node.Neighbors.Where(n => n.Similarity >= CandidateSimilarity))
            {
                AddPair(node.Id, neighbor.NodeId);
                AddPair(neighbor.NodeId, node.Id);
            }
        }

        var weighted = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, double> Vector(string id)
        {
            if (!weighted.TryGetValue(id, out var vector))
            {
                weighted[id] = vector = GeometricMemoryMath.Weight(
                    GeometricMemoryMath.BuildMemoryTermFrequency(bodies[id]), index.Idf);
            }

            return vector;
        }

        var found = new List<MemoryDreamSuggestion>();
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The copy most worth keeping comes first; later copies are compared with the ones that stay.
        var order = index.Nodes
            .Where(n => pairs.ContainsKey(n.Id) && bodies.ContainsKey(n.Id) && !alreadySuggested.Contains(n.Id))
            .OrderBy(n => IsProtected(projects, n.ProjectId, n.ItemId) ? 0 : 1)
            .ThenBy(n => GeometricMemoryPassages.IsOriginalSource(n) ? 0 : 1)
            .ThenByDescending(n => bodies[n.Id].Length)
            .ThenBy(n => n.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var node in order)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MemoryDreamSuggestion? suggestion = null;
            foreach (string otherId in pairs[node.Id].Where(kept.Contains).OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            {
                var other = byId[otherId];
                if (!MayCompare(projects, node.ProjectId, other.ProjectId))
                {
                    continue;
                }

                double score = GeometricMemoryMath.Cosine(Vector(node.Id), Vector(otherId));
                if (score < NearDuplicateScore)
                {
                    continue;
                }

                var decisive = DecisiveDifferences(bodies[node.Id], bodies[otherId]);
                if (decisive.Count > 0)
                {
                    notes.Add(new MemoryDreamNote(
                        LooksAlike,
                        $"\"{node.Title}\" and \"{other.Title}\" are almost the same, but differ in {Join(decisive)}. One may be out of date.",
                        [node.Id, otherId]));
                    continue;
                }

                int only = SentencesOnlyIn(bodies[node.Id], bodies[otherId]);
                string difference = only == 0
                    ? "Every sentence is also in the other one."
                    : only == 1 ? "1 sentence is worded differently." : $"{only} sentences are worded differently.";
                suggestion = Suggest(
                    MemoryDreamKind.NearDuplicate,
                    node,
                    $"Almost the same as \"{other.Title}\" in {other.ProjectName}, which stays. {difference}") with
                {
                    KeptNodeId = other.Id,
                    KeptProjectId = other.ProjectId,
                    KeptItemId = other.ItemId,
                    KeptContentHash = other.ContentHash,
                };
                break;
            }

            if (suggestion is null)
            {
                kept.Add(node.Id);
            }
            else
            {
                found.Add(suggestion);
            }
        }

        return found;
    }

    /// <summary>A private project is compared only with itself, so its titles never show up beside others.</summary>
    private static bool MayCompare(IReadOnlyDictionary<string, LibraryProject> projects, string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return projects.TryGetValue(a, out var first) && first.Sharing == ProjectSharing.Shared &&
               projects.TryGetValue(b, out var second) && second.Sharing == ProjectSharing.Shared;
    }

    /// <summary>
    /// Numbers and words such as "not" that differ. Term matching ignores both, so without this check
    /// "85 euro" and "110 euro" would count as the same note.
    /// </summary>
    internal static IReadOnlyList<string> DecisiveDifferences(string a, string b)
    {
        static Dictionary<string, int> Count(string text) => WordRegex.Matches(GeometricMemoryMath.FoldForMatch(text))
            .Select(m => m.Value)
            .Where(w => w.Any(char.IsDigit) || Negations.Contains(w))
            .GroupBy(w => w, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var left = Count(a);
        var right = Count(b);
        return left.Keys.Union(right.Keys, StringComparer.Ordinal)
            .Where(w => left.GetValueOrDefault(w) != right.GetValueOrDefault(w))
            .OrderBy(w => w, StringComparer.Ordinal)
            .ToList();
    }

    private static int SentencesOnlyIn(string text, string other)
    {
        static string Plain(string value) => string.Join(' ', WordRegex.Matches(value).Select(m => m.Value.ToLowerInvariant()));
        string all = " " + Plain(other) + " ";
        return SentenceBreak.Split(text)
            .Select(Plain)
            .Count(s => s.Length > 0 && !all.Contains(" " + s + " ", StringComparison.Ordinal));
    }

    private static void AddOtherNotes(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, string> bodies,
        List<MemoryDreamSuggestion> suggestions,
        List<MemoryDreamNote> notes)
    {
        var suggested = suggestions.Select(s => s.NodeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var node in Ordered(index).Where(n =>
                     !suggested.Contains(n.Id) &&
                     bodies.ContainsKey(n.Id) &&
                     n.Neighbors.All(nb => nb.Similarity < GeometricMemoryMath.MinQuerySimilarity)))
        {
            notes.Add(new MemoryDreamNote(
                StandsAlone,
                $"\"{node.Title}\" shares almost no words with the rest. That makes it rare, not useless.",
                [node.Id]));
        }

        foreach (var item in index.Skipped.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase))
        {
            notes.Add(new MemoryDreamNote(Unreadable, $"\"{item.Title}\" could not be read. Try importing it again.", []));
        }
    }

    /// <summary>
    /// Asks memory for sentences it holds, with and without the suggested items. A suggestion that costs an
    /// answer is taken out. This is a safety check, not proof that memory became better.
    /// </summary>
    private static (int Questions, int Dropped) SelfTest(
        LibraryStore library,
        GeometricMemoryStore memory,
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, string> bodies,
        List<MemoryDreamSuggestion> suggestions,
        CancellationToken cancellationToken)
    {
        if (suggestions.Count == 0)
        {
            return (0, 0);
        }

        var probes = BuildProbes(index, bodies, suggestions);
        var full = memory.OpenSnapshot(library, index);
        var answerable = probes.Where(p =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return full(p.Question, SelfTestTopK).Any(p.IsAnswer);
        }).ToList();

        int dropped = 0;
        for (int round = 0; ; round++)
        {
            var hidden = suggestions.Select(s => s.NodeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (hidden.Count == 0)
            {
                return (answerable.Count, dropped);
            }

            var after = memory.OpenSnapshot(library, GeometricMemoryStore.Without(index, hidden));
            var lost = answerable.Where(p =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return !after(p.Question, SelfTestTopK).Any(p.IsAnswer);
            }).ToList();
            if (lost.Count == 0)
            {
                return (answerable.Count, dropped);
            }

            int removed = round >= MaxSelfTestRounds
                ? suggestions.RemoveAll(_ => true)
                : suggestions.RemoveAll(s => lost.Any(p => p.Concerns(s)));

            // Nobody in particular is to blame: hiding all of them together moved the answer. Offer none.
            dropped += removed > 0 ? removed : suggestions.RemoveAll(_ => true);
        }
    }

    private static List<Probe> BuildProbes(
        GeometricMemoryIndex index,
        IReadOnlyDictionary<string, string> bodies,
        List<MemoryDreamSuggestion> suggestions)
    {
        // The user said a replaced text no longer counts, so it needs no answer. Its successor does.
        var duplicates = suggestions
            .Where(s => s.Kind == MemoryDreamKind.NearDuplicate)
            .ToDictionary(s => s.NodeId, s => s.KeptNodeId!, StringComparer.OrdinalIgnoreCase);
        var garbage = suggestions
            .Where(s => s.Kind != MemoryDreamKind.NearDuplicate)
            .Select(s => s.NodeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var involved = duplicates.Keys
            .Concat(suggestions.Where(s => s.KeptNodeId is not null).Select(s => s.KeptNodeId!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodes = Ordered(index).Where(n => bodies.ContainsKey(n.Id) && !garbage.Contains(n.Id)).ToList();
        var others = nodes.Where(n => !involved.Contains(n.Id)).ToList();
        int step = Math.Max(1, (int)Math.Ceiling(others.Count / (double)MaxTestedItems));
        var tested = nodes.Where(n => involved.Contains(n.Id))
            .Concat(others.Where((_, i) => i % step == 0));

        var probes = new List<Probe>();
        foreach (var node in tested)
        {
            var sentences = SentenceBreak.Split(bodies[node.Id])
                .Select(s => s.Trim())
                .Where(s => s.Length is >= 30 and <= 240 && !s.StartsWith('#') &&
                            GeometricMemoryMath.BuildMemoryTermFrequency(s).Count >= 4)
                .ToList();
            if (sentences.Count == 0)
            {
                continue;
            }

            var answers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { node.Id };
            if (duplicates.TryGetValue(node.Id, out string? keptId))
            {
                answers.Add(keptId);
            }

            // One question from the start and one from halfway, so long texts are not judged by their preface.
            foreach (string sentence in new[] { sentences[0], sentences[sentences.Count / 2] }.Distinct(StringComparer.Ordinal))
            {
                probes.Add(new Probe(sentence, answers));
            }
        }

        return probes;
    }

    private static IEnumerable<GeometricMemoryNode> Ordered(GeometricMemoryIndex index) =>
        index.Nodes.OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Id, StringComparer.OrdinalIgnoreCase);

    private static MemoryDreamSuggestion Suggest(MemoryDreamKind kind, GeometricMemoryNode node, string reason) =>
        new(kind, node.Id, node.ProjectId, node.ItemId, node.Title, node.ContentHash ?? string.Empty, reason);

    private static string Join(IReadOnlyList<string> words)
    {
        string text = string.Join(", ", words.Take(4).Select(w => "\"" + w + "\""));
        return words.Count > 4 ? text + $", and {words.Count - 4} more" : text;
    }

    private sealed record Probe(string Question, HashSet<string> Answers)
    {
        public bool IsAnswer(string nodeId) => Answers.Contains(nodeId);

        public bool Concerns(MemoryDreamSuggestion suggestion) =>
            Answers.Contains(suggestion.NodeId) ||
            (suggestion.KeptNodeId is not null && Answers.Contains(suggestion.KeptNodeId));
    }
}

/// <summary>
/// Remembers what never to suggest again, in <c>memory/dream.json</c>. Written only when a person says so.
/// It holds ids and hashes, no titles or text.
/// </summary>
internal static class MemoryDreamDecisions
{
    public static string PathFor(GeometricMemoryStore memory) => Path.Combine(memory.MemoryDirectory, "dream.json");

    public static HashSet<string> Load(GeometricMemoryStore memory)
    {
        try
        {
            string path = PathFor(memory);
            return File.Exists(path)
                ? new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [], StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void NeverAgain(GeometricMemoryStore memory, MemoryDreamSuggestion suggestion) =>
        Change(memory, keys => keys.Add(suggestion.Key));

    public static void AllowAgain(GeometricMemoryStore memory, MemoryDreamSuggestion suggestion) =>
        Change(memory, keys => keys.Remove(suggestion.Key));

    private static void Change(GeometricMemoryStore memory, Action<HashSet<string>> change)
    {
        var keys = Load(memory);
        change(keys);
        Directory.CreateDirectory(memory.MemoryDirectory);
        AtomicFile.WriteAllText(
            PathFor(memory),
            JsonSerializer.Serialize(keys.OrderBy(k => k, StringComparer.Ordinal).ToList()));
    }
}
