using System.Text.RegularExpressions;

namespace Folio.App.Ai;

public enum DiffKind
{
    Same,
    Added,
    Removed,
}

public sealed record DiffRun(DiffKind Kind, string Text);

/// <summary>One line of an article, with the words that differ.</summary>
public sealed record DiffLine(IReadOnlyList<DiffRun> Runs)
{
    public bool IsSame => Runs.All(r => r.Kind == DiffKind.Same);
    public bool IsNew => Runs.All(r => r.Kind == DiffKind.Added);
    public bool IsGone => Runs.All(r => r.Kind == DiffKind.Removed);
}

/// <summary>
/// Compares two versions of an article. It first finds the paragraphs that belong together, and then the words
/// that differ inside them. A paragraph with little in common is shown as removed and added.
/// </summary>
public static class ArticleDiff
{
    private const double SameParagraph = 0.4;
    private static readonly Regex Token = new(@"\s+|[\p{L}\p{N}]+|.", RegexOptions.CultureInvariant);

    public static IReadOnlyList<DiffLine> Compare(string before, string after)
    {
        List<string> old = Lines(before);
        List<string> now = Lines(after);
        List<Dictionary<string, int>> oldWords = old.Select(Words).ToList();
        List<Dictionary<string, int>> nowWords = now.Select(Words).ToList();
        var best = new double[old.Count + 1, now.Count + 1];
        var alike = new double[old.Count, now.Count];
        for (int i = old.Count - 1; i >= 0; i--)
        {
            for (int j = now.Count - 1; j >= 0; j--)
            {
                alike[i, j] = old[i] == now[j] ? 1.1 : Alike(oldWords[i], nowWords[j]);
                best[i, j] = Math.Max(best[i + 1, j], best[i, j + 1]);
                if (alike[i, j] >= SameParagraph)
                {
                    best[i, j] = Math.Max(best[i, j], alike[i, j] + best[i + 1, j + 1]);
                }
            }
        }

        var lines = new List<DiffLine>();
        int a = 0;
        int b = 0;
        while (a < old.Count || b < now.Count)
        {
            if (a < old.Count && b < now.Count && alike[a, b] >= SameParagraph &&
                best[a, b] == alike[a, b] + best[a + 1, b + 1])
            {
                lines.Add(new DiffLine(InLine(old[a++], now[b++])));
            }
            else if (a < old.Count && (b == now.Count || best[a, b] == best[a + 1, b]))
            {
                lines.Add(new DiffLine([new DiffRun(DiffKind.Removed, old[a++])]));
            }
            else
            {
                lines.Add(new DiffLine([new DiffRun(DiffKind.Added, now[b++])]));
            }
        }

        return lines;
    }

    private static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();

    private static Dictionary<string, int> Words(string line) =>
        Token.Matches(line).Select(m => m.Value.ToLowerInvariant()).Where(w => char.IsLetterOrDigit(w[0]))
            .GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());

    private static double Alike(Dictionary<string, int> one, Dictionary<string, int> other)
    {
        int total = one.Values.Sum() + other.Values.Sum();
        return total == 0 ? 0 : 2.0 * one.Sum(w => Math.Min(w.Value, other.GetValueOrDefault(w.Key))) / total;
    }

    private static List<DiffRun> InLine(string before, string after)
    {
        if (before == after)
        {
            return [new DiffRun(DiffKind.Same, before)];
        }

        string[] old = Token.Matches(before).Select(m => m.Value).ToArray();
        string[] now = Token.Matches(after).Select(m => m.Value).ToArray();
        var length = new int[old.Length + 1, now.Length + 1];
        for (int i = old.Length - 1; i >= 0; i--)
        {
            for (int j = now.Length - 1; j >= 0; j--)
            {
                length[i, j] = old[i] == now[j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
            }
        }

        // Removed and added words between two pieces that stayed the same go together.
        var runs = new List<DiffRun>();
        string same = string.Empty;
        string removed = string.Empty;
        string added = string.Empty;
        void Flush()
        {
            if (removed.Length > 0)
            {
                runs.Add(new DiffRun(DiffKind.Removed, removed));
            }

            if (added.Length > 0)
            {
                runs.Add(new DiffRun(DiffKind.Added, added));
            }

            removed = added = string.Empty;
        }

        void EndSame(bool last)
        {
            if (same.Length == 0)
            {
                return;
            }

            // A loose short word between two changes makes the text hard to read.
            if (!last && same.Trim().Length <= 3 && (removed.Length > 0 || added.Length > 0))
            {
                removed += same;
                added += same;
            }
            else
            {
                Flush();
                runs.Add(new DiffRun(DiffKind.Same, same));
            }

            same = string.Empty;
        }

        int a = 0;
        int b = 0;
        while (a < old.Length || b < now.Length)
        {
            if (a < old.Length && b < now.Length && old[a] == now[b])
            {
                same += old[a++];
                b++;
                continue;
            }

            EndSame(last: false);
            if (b == now.Length || (a < old.Length && length[a + 1, b] >= length[a, b + 1]))
            {
                removed += old[a++];
            }
            else
            {
                added += now[b++];
            }
        }

        EndSame(last: true);
        Flush();
        return runs;
    }
}
