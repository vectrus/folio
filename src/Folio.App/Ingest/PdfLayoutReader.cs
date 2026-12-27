using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Ingest;

/// <summary>One glyph in reading direction: X runs along the text line, Y is the baseline (up is positive).</summary>
internal readonly record struct PdfGlyph(string Text, double X, double EndX, double Y, double Size);

/// <summary>One text line with its words already separated.</summary>
internal sealed record PdfTextLine(
    string Text,
    double Left,
    double Right,
    double Y,
    double Size,
    double FirstWordWidth,
    bool IsContentsEntry = false);

/// <summary>
/// Rebuilds words, lines, paragraphs, and headings from glyph positions. Many PDFs (LaTeX, InDesign) store no
/// space characters at all: words are only separated by moving the pen. Reading the glyphs in file order then
/// gives "Itislate,andthehouseisquiet". Pure logic, no PDF library, so it can be tested directly.
/// </summary>
internal static class PdfLayoutReader
{
    /// <summary>Smallest gap (in em) that counts as a space when the line has no space characters.</summary>
    private const double WordGap = 0.13;

    /// <summary>The same when the line does have space characters, so letter-spaced text stays whole.</summary>
    private const double WordGapWithRealSpaces = 0.30;

    /// <summary>Between WordGap and this, a gap may also be letter-spacing; compare it with its neighbours.</summary>
    private const double CertainWordGap = 0.20;

    private static readonly Regex Leaders = new(@"(?:\s*[.·…]){4,}\s*", RegexOptions.Compiled);
    private static readonly Regex ContentsEnd = new(@" … (?:\d{1,4}|[ivxlcdm]{1,7})$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PageNumber = new(@"^[-–—\s]*(?:\d{1,4}|[ivxlcdm]{1,7})[-–—\s]*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Numbered = new(@"^\d{1,3}[.)]\s", RegexOptions.Compiled);
    private static readonly Regex HyphenatedWord = new(@"\p{L}+(?:-\p{L}+)+", RegexOptions.Compiled);
    private static readonly Regex MarkdownStart = new(@"^(?:#{1,6}\s|>|[+*-]\s|```|~~~)", RegexOptions.Compiled);

    private const string Bullets = "•◦▪●‣∙";
    private const string Hyphens = "-\u00AD\u2010";

    // ---- Glyphs to lines ----

    public static List<PdfTextLine> BuildLines(IEnumerable<PdfGlyph> glyphs)
    {
        var lines = new List<PdfTextLine>();
        var current = new List<PdfGlyph>();
        double lineY = 0, lineSize = 0;

        foreach (PdfGlyph glyph in glyphs)
        {
            if (string.IsNullOrEmpty(glyph.Text))
            {
                continue;
            }

            if (current.Count > 0)
            {
                PdfGlyph last = current[^1];
                double size = Math.Max(Math.Max(glyph.Size, lineSize), 1);

                // Bold is sometimes faked by printing the same letter twice.
                if (glyph.Text == last.Text && !string.IsNullOrWhiteSpace(glyph.Text) &&
                    Math.Abs(glyph.X - last.X) < 0.08 * size && Math.Abs(glyph.Y - last.Y) < 0.08 * size)
                {
                    continue;
                }

                bool otherBaseline = Math.Abs(glyph.Y - lineY) > 0.5 * size;
                bool jumpedBack = glyph.X < last.EndX - 1.5 * size;
                if (otherBaseline || jumpedBack)
                {
                    AddLine(lines, current);
                    current.Clear();
                }
            }

            if (current.Count == 0)
            {
                lineY = glyph.Y;
                lineSize = glyph.Size;
            }
            else if (glyph.Size > lineSize)
            {
                // A line can open with a raised or small glyph; follow the main text.
                lineY = glyph.Y;
                lineSize = glyph.Size;
            }

            current.Add(glyph);
        }

        AddLine(lines, current);

        // One or two hits are more likely table rows ("Revision   17") than a table of contents.
        if (lines.Count(l => l.IsContentsEntry) < 3)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].IsContentsEntry)
                {
                    lines[i] = lines[i] with
                    {
                        Text = lines[i].Text.Replace(" … ", " ", StringComparison.Ordinal),
                        IsContentsEntry = false,
                    };
                }
            }
        }

        return lines;
    }

    private static void AddLine(List<PdfTextLine> lines, List<PdfGlyph> glyphs)
    {
        List<PdfGlyph> ink = glyphs.Where(g => !string.IsNullOrWhiteSpace(g.Text)).ToList();
        if (ink.Count == 0)
        {
            return;
        }

        // Which ink glyphs follow a real space character?
        var afterSpace = new bool[ink.Count];
        bool pending = false, realSpaces = false;
        int index = 0;
        foreach (PdfGlyph glyph in glyphs)
        {
            if (string.IsNullOrWhiteSpace(glyph.Text))
            {
                pending = index > 0;
                continue;
            }

            afterSpace[index] = pending;
            realSpaces |= pending;
            pending = false;
            index++;
        }

        // Gap before each glyph, in em.
        var gaps = new double[ink.Count];
        for (int i = 1; i < ink.Count; i++)
        {
            gaps[i] = (ink[i].X - ink[i - 1].EndX) / Math.Max(Math.Max(ink[i].Size, ink[i - 1].Size), 1);
        }

        double tracking = LineTracking(ink, gaps);
        double minimum = tracking + (realSpaces ? WordGapWithRealSpaces : WordGap);

        var text = new StringBuilder();
        double firstWordEnd = ink[^1].EndX;
        bool firstWordDone = false;
        for (int i = 0; i < ink.Count; i++)
        {
            bool space = i > 0 && (afterSpace[i] || (gaps[i] > minimum && !IsLetterSpacing(gaps, i)));
            if (space)
            {
                if (!firstWordDone)
                {
                    firstWordEnd = ink[i - 1].EndX;
                    firstWordDone = true;
                }

                // "Chapter 1 <wide gap> 10" is a contents entry without dots.
                bool numberAtEnd = gaps[i] > 3 && ink.Skip(i).All(g => g.Text.All(char.IsDigit)) && ink.Count - i <= 4;
                text.Append(numberAtEnd ? " … " : " ");
            }

            text.Append(ink[i].Text);
        }

        string value = Leaders.Replace(ExpandLigatures(text.ToString()), " … ").Trim();
        if (value.Length == 0 || value == "…")
        {
            return;
        }

        // The size that most of the line is set in.
        double lineSize = ink.GroupBy(g => Math.Round(g.Size * 2) / 2)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key)
            .First().Average(g => g.Size);
        double y = ink.OrderByDescending(g => g.Size).First().Y;
        lines.Add(new PdfTextLine(
            value, ink[0].X, ink[^1].EndX, y, lineSize, firstWordEnd - ink[0].X, ContentsEnd.IsMatch(value)));
    }

    /// <summary>Letter-spacing of a whole line ("I N T R O"): the usual gap between letters, 0 for normal text.</summary>
    private static double LineTracking(List<PdfGlyph> ink, double[] gaps)
    {
        // Letters only: the dots in "Title . . . . . 12" are always far apart.
        double[] sorted = Enumerable.Range(1, gaps.Length - 1)
            .Where(i => char.IsLetter(ink[i].Text[0]) && char.IsLetter(ink[i - 1].Text[0]))
            .Select(i => gaps[i])
            .OrderBy(g => g)
            .ToArray();
        if (sorted.Length < 5)
        {
            return 0;
        }

        // The low quarter, so one letter-spaced word in a normal line does not count for the whole line.
        double usual = sorted[sorted.Length / 4];
        return usual is > 0.08 and < 0.35 ? usual : 0;
    }

    /// <summary>Letter-spaced small caps inside a normal line: the gaps on both sides are about as wide.</summary>
    private static bool IsLetterSpacing(double[] gaps, int i)
    {
        if (gaps[i] >= CertainWordGap)
        {
            return false;
        }

        double before = i > 1 ? gaps[i - 1] : double.PositiveInfinity;
        double after = i + 1 < gaps.Length ? gaps[i + 1] : double.PositiveInfinity;
        double neighbour = Math.Min(before, after);
        return !double.IsInfinity(neighbour) && neighbour > 0.08 && gaps[i] < 1.5 * neighbour;
    }

    private static string ExpandLigatures(string text)
    {
        if (!text.Any(c => c is >= '\uFB00' and <= '\uFB06'))
        {
            return text;
        }

        return text
            .Replace("\uFB00", "ff", StringComparison.Ordinal)
            .Replace("\uFB01", "fi", StringComparison.Ordinal)
            .Replace("\uFB02", "fl", StringComparison.Ordinal)
            .Replace("\uFB03", "ffi", StringComparison.Ordinal)
            .Replace("\uFB04", "ffl", StringComparison.Ordinal)
            .Replace("\uFB05", "st", StringComparison.Ordinal)
            .Replace("\uFB06", "st", StringComparison.Ordinal);
    }

    // ---- Lines to Markdown ----

    public static string ToMarkdown(IReadOnlyList<List<PdfTextLine>> pages)
    {
        List<PdfTextLine> all = pages.SelectMany(p => p).ToList();
        if (all.Count == 0)
        {
            return string.Empty;
        }

        double bodySize = BodySize(all);
        double leading = TypicalLeading(pages, bodySize);
        List<List<PdfTextLine>> clean = RemoveRunningHeads(pages, bodySize, leading);

        var hyphenated = new HashSet<string>(
            all.SelectMany(l => HyphenatedWord.Matches(l.Text)).Select(m => m.Value),
            StringComparer.OrdinalIgnoreCase);

        var blocks = new List<Block>();
        foreach (List<PdfTextLine> page in clean)
        {
            foreach (List<PdfTextLine> column in SplitColumns(page))
            {
                AddColumn(blocks, column, bodySize, leading, hyphenated);
            }
        }

        return Render(blocks);
    }

    private enum BlockKind
    {
        Paragraph,
        Heading,
        ListItem,
        Contents,
    }

    private sealed class Block(BlockKind kind, string text, PdfTextLine first)
    {
        public BlockKind Kind { get; } = kind;
        public StringBuilder Text { get; } = new(text);
        public PdfTextLine First { get; } = first;
        public PdfTextLine Last { get; set; } = first;
        public int LineCount { get; set; } = 1;
    }

    /// <summary>
    /// The size of the running text. Papers can hold more small print (references, tables) than running
    /// text, so the largest size with a good share of the text counts. Headings never have that share.
    /// </summary>
    private static double BodySize(List<PdfTextLine> lines)
    {
        var sizes = lines.GroupBy(l => Math.Round(l.Size * 2) / 2)
            .Select(g => (Size: g.Average(l => l.Size), Characters: g.Sum(l => l.Text.Length)))
            .ToList();
        int most = sizes.Max(s => s.Characters);
        return sizes.Where(s => s.Characters >= 0.4 * most).Max(s => s.Size);
    }

    private static double TypicalLeading(IReadOnlyList<List<PdfTextLine>> pages, double bodySize)
    {
        var steps = new List<double>();
        foreach (List<PdfTextLine> page in pages)
        {
            for (int i = 1; i < page.Count; i++)
            {
                double step = page[i - 1].Y - page[i].Y;
                if (step > 0.6 * bodySize && step < 3 * bodySize && IsBodySize(page[i].Size, bodySize))
                {
                    steps.Add(step);
                }
            }
        }

        if (steps.Count == 0)
        {
            return 1.4 * bodySize;
        }

        steps.Sort();
        return steps[steps.Count / 2];
    }

    private static bool IsBodySize(double size, double bodySize) => Math.Abs(size - bodySize) <= 0.08 * bodySize;

    /// <summary>
    /// Drops page numbers and running heads. A head counts only when its text repeats at the same height on
    /// several pages, so an ordinary first line is never lost.
    /// </summary>
    private static List<List<PdfTextLine>> RemoveRunningHeads(
        IReadOnlyList<List<PdfTextLine>> pages,
        double bodySize,
        double leading)
    {
        if (pages.Count(p => p.Count > 0) < 3)
        {
            return pages.Select(p => p.ToList()).ToList();
        }

        HashSet<int> topBands = RepeatedBands(pages, top: true);
        HashSet<int> bottomBands = RepeatedBands(pages, top: false);
        int numberedPages = pages.Count(p => Edge(p, top: false) is { } l && PageNumber.IsMatch(l.Text)) +
                            pages.Count(p => Edge(p, top: true) is { } l && PageNumber.IsMatch(l.Text));

        var result = new List<List<PdfTextLine>>();
        foreach (List<PdfTextLine> page in pages)
        {
            List<PdfTextLine> kept = page.ToList();
            foreach (bool top in new[] { false, true })
            {
                // Twice: a page number can sit under or above a running foot or head.
                for (int pass = 0; pass < 2; pass++)
                {
                    PdfTextLine? edge = Edge(kept, top);
                    if (edge is null || !StandsApart(kept, edge, top, leading))
                    {
                        break;
                    }

                    bool number = numberedPages >= 3 && PageNumber.IsMatch(edge.Text);
                    bool head = (top ? topBands : bottomBands).Any(b => Math.Abs(b - Band(edge.Y)) <= 1) &&
                                edge.Size <= 1.08 * bodySize;
                    if (!number && !head)
                    {
                        break;
                    }

                    kept.Remove(edge);
                }
            }

            result.Add(kept);
        }

        return result;
    }

    private static int Band(double y) => (int)Math.Round(y / 2);

    private static PdfTextLine? Edge(List<PdfTextLine> page, bool top) =>
        page.Count == 0 ? null : top ? page.MaxBy(l => l.Y) : page.MinBy(l => l.Y);

    private static bool StandsApart(List<PdfTextLine> page, PdfTextLine edge, bool top, double leading)
    {
        List<PdfTextLine> others = page.Where(l => !ReferenceEquals(l, edge)).ToList();
        if (others.Count == 0)
        {
            return false;
        }

        double distance = top ? edge.Y - others.Max(l => l.Y) : others.Min(l => l.Y) - edge.Y;
        return distance > 1.25 * leading;
    }

    private static HashSet<int> RepeatedBands(IReadOnlyList<List<PdfTextLine>> pages, bool top)
    {
        var seen = new Dictionary<(int Band, string Text), int>();
        foreach (List<PdfTextLine> page in pages)
        {
            if (Edge(page, top) is not { } edge)
            {
                continue;
            }

            string key = new(edge.Text.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
            if (key.Length >= 3)
            {
                seen[(Band(edge.Y), key)] = seen.GetValueOrDefault((Band(edge.Y), key)) + 1;
            }
        }

        return seen.Where(p => p.Value >= 3).Select(p => p.Key.Band).ToHashSet();
    }

    /// <summary>A new column starts where the text jumps back up the page.</summary>
    private static IEnumerable<List<PdfTextLine>> SplitColumns(List<PdfTextLine> page)
    {
        var column = new List<PdfTextLine>();
        foreach (PdfTextLine line in page)
        {
            if (column.Count > 0 && line.Y > column[^1].Y + 0.5 * line.Size)
            {
                yield return column;
                column = new List<PdfTextLine>();
            }

            column.Add(line);
        }

        if (column.Count > 0)
        {
            yield return column;
        }
    }

    private static void AddColumn(
        List<Block> blocks,
        List<PdfTextLine> column,
        double bodySize,
        double leading,
        HashSet<string> hyphenated)
    {
        double right = column.Max(l => l.Right);
        double left = column.Min(l => l.Left);
        PdfTextLine? previous = null;
        Block? dropCap = null;

        for (int i = 0; i < column.Count; i++)
        {
            PdfTextLine line = column[i];
            PdfTextLine? next = i + 1 < column.Count ? column[i + 1] : null;

            // A large first letter belongs to the word on the next line.
            if (line.Size > 1.5 * bodySize && line.Text.Length == 1 && char.IsLetter(line.Text[0]) && next is not null)
            {
                dropCap = new Block(BlockKind.Paragraph, line.Text, line);
                blocks.Add(dropCap);
                previous = line;
                continue;
            }

            if (dropCap is not null)
            {
                dropCap.Text.Append(line.Text);
                dropCap.Last = line;
                dropCap.LineCount = 2;
                dropCap = null;
                previous = line;
                continue;
            }

            Block? open = blocks.Count > 0 ? blocks[^1] : null;

            if (IsHeading(line, previous, next, bodySize, leading, right - left))
            {
                bool wraps = open is { Kind: BlockKind.Heading } && previous is not null &&
                             ReferenceEquals(open.Last, previous) &&
                             Math.Abs(open.Last.Size - line.Size) <= 0.04 * line.Size &&
                             previous.Y - line.Y <= 1.8 * line.Size;
                if (wraps)
                {
                    Join(open!, line, hyphenated);
                }
                else
                {
                    blocks.Add(new Block(BlockKind.Heading, line.Text, line));
                }
            }
            else if (line.IsContentsEntry)
            {
                blocks.Add(new Block(BlockKind.Contents, line.Text, line));
            }
            else if (Bullets.Contains(line.Text[0]) && line.Text.Length > 1)
            {
                blocks.Add(new Block(BlockKind.ListItem, line.Text[1..].TrimStart(), line));
            }
            else if (open is { Kind: BlockKind.Paragraph or BlockKind.ListItem } &&
                     (previous is null
                         ? ContinuesAcrossBreak(open, line, left)
                         : ContinuesParagraph(open, previous, line, leading, RightEdge(column, line), column.Count)))
            {
                Join(open, line, hyphenated);
            }
            else
            {
                blocks.Add(new Block(BlockKind.Paragraph, line.Text, line));
            }

            previous = line;
        }
    }

    private static bool IsHeading(
        PdfTextLine line,
        PdfTextLine? previous,
        PdfTextLine? next,
        double bodySize,
        double leading,
        double columnWidth)
    {
        if (line.IsContentsEntry || line.Text.Length > 200 || line.Text.Count(char.IsLetter) < 2)
        {
            return false;
        }

        if (line.Size >= 1.15 * bodySize)
        {
            return true;
        }

        // Only slightly larger: accept it when it also looks and stands like a heading.
        return line.Size >= 1.07 * bodySize &&
               line.Right - line.Left < 0.8 * columnWidth &&
               !".,;:".Contains(line.Text[^1]) &&
               (previous is null || previous.Y - line.Y > 1.2 * leading) &&
               next is not null && IsBodySize(next.Size, bodySize) && next.Size < line.Size - 0.3;
    }

    /// <summary>
    /// Where lines of this size and margin end. A title or centred line over the full page width says
    /// nothing about the narrower text below it.
    /// </summary>
    private static double RightEdge(List<PdfTextLine> column, PdfTextLine line) =>
        column.Where(l => IsBodySize(l.Size, line.Size) && Math.Abs(l.Left - line.Left) <= 2 * line.Size)
            .Max(l => l.Right);

    private static bool ContinuesParagraph(
        Block open,
        PdfTextLine previous,
        PdfTextLine line,
        double leading,
        double right,
        int columnLines)
    {
        double size = Math.Max(line.Size, 1);
        double step = previous.Y - line.Y;
        if (step > Math.Max(1.2 * leading, 1.2 * size) || Math.Abs(previous.Size - line.Size) > 0.12 * size)
        {
            return false;
        }

        if (Numbered.IsMatch(line.Text) && (Numbered.IsMatch(open.Text.ToString()) || line.Left > previous.Left + 0.8 * size))
        {
            return false;
        }

        if (open.Kind == BlockKind.ListItem || Numbered.IsMatch(open.Text.ToString()))
        {
            // Wrapped list text hangs to the right of its bullet or number.
            return line.Left > open.First.Left + 0.3 * size ||
                   (open.Kind != BlockKind.ListItem && Math.Abs(line.Left - open.First.Left) <= 0.3 * size);
        }

        if (line.Left > previous.Left + 0.8 * size)
        {
            return false; // First-line indent.
        }

        if (line.Left < previous.Left - 0.8 * size && open.LineCount > 1)
        {
            return false; // Back from an indented quotation.
        }

        // If the next word would have fitted, the author ended the line on purpose.
        double room = right - previous.Right;
        return columnLines < 4 || room <= line.FirstWordWidth + 0.8 * size;
    }

    /// <summary>Does a paragraph run on over a page or column break?</summary>
    private static bool ContinuesAcrossBreak(Block open, PdfTextLine line, double left)
    {
        if (Math.Abs(open.Last.Size - line.Size) > 0.12 * line.Size || Numbered.IsMatch(line.Text))
        {
            return false;
        }

        string text = open.Text.ToString().TrimEnd();
        if (text.Length == 0)
        {
            return false;
        }

        if (char.IsLower(line.Text[0]))
        {
            return true;
        }

        bool indented = line.Left > left + 0.8 * line.Size;
        return !indented && open.LineCount > 1 && (char.IsLetterOrDigit(text[^1]) || text[^1] is ',' or ';' || Hyphens.Contains(text[^1]));
    }

    private static void Join(Block block, PdfTextLine line, HashSet<string> hyphenated)
    {
        StringBuilder text = block.Text;
        bool hyphen = text.Length > 1 && Hyphens.Contains(text[^1]) && char.IsLetter(text[^2]) && char.IsLetter(line.Text[0]);
        if (!hyphen)
        {
            text.Append(' ');
        }
        else if (char.IsLower(line.Text[0]) && !IsKnownCompound(text, line.Text, hyphenated))
        {
            text.Length--; // "Königs-" + "berg"
        }

        text.Append(line.Text);
        block.Last = line;
        block.LineCount++;
    }

    /// <summary>Keeps "well-known" when the document also writes it with a hyphen in the middle of a line.</summary>
    private static bool IsKnownCompound(StringBuilder text, string next, HashSet<string> hyphenated)
    {
        int start = text.Length - 1;
        while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '-'))
        {
            start--;
        }

        string tail = new(next.TakeWhile(c => char.IsLetter(c) || c == '-').ToArray());
        return hyphenated.Contains(text.ToString(start, text.Length - 1 - start) + "-" + tail);
    }

    private static string Render(List<Block> blocks)
    {
        // Heading sizes from large to small become #, ##, ###, ####.
        var levels = new List<double>();
        foreach (double size in blocks.Where(b => b.Kind == BlockKind.Heading).Select(b => b.First.Size).OrderByDescending(s => s))
        {
            if (levels.Count == 0 || levels[^1] - size > 0.04 * size)
            {
                levels.Add(size);
            }
        }

        var output = new StringBuilder();
        BlockKind? before = null;
        foreach (Block block in blocks)
        {
            string text = block.Text.ToString().Trim();
            if (text.Length == 0)
            {
                continue;
            }

            bool list = block.Kind is BlockKind.ListItem or BlockKind.Contents;
            if (output.Length > 0)
            {
                output.Append(list && before == block.Kind ? "\n" : "\n\n");
            }

            if (block.Kind == BlockKind.Heading)
            {
                int level = levels.FindIndex(s => Math.Abs(s - block.First.Size) <= 0.04 * s + 0.01);
                output.Append('#', Math.Clamp(level + 1, 1, 4)).Append(' ').Append(text);
            }
            else if (list)
            {
                output.Append("- ").Append(text);
            }
            else
            {
                output.Append(MarkdownStart.IsMatch(text) ? "\\" + text : text);
            }

            before = block.Kind;
        }

        return output.ToString();
    }
}
