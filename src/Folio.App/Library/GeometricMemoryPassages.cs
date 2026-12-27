using Folio.App.Ai;

namespace Folio.App.Library;

/// <summary>
/// Heading-aware passages for geometric-memory retrieval.
/// Wraps <see cref="TextChunker"/> for oversized blocks and does not change it.
/// Character ranges refer to newline-normalized Markdown.
/// </summary>
internal static class GeometricMemoryPassages
{
    public const int TargetChars = 1200;
    public const int MinChars = 280;
    public const int LongQueryChars = 1600;

    public static string Normalize(string? markdown) =>
        (markdown ?? string.Empty).Replace("\r\n", "\n");

    public static List<GeometricMemoryPassage> Split(string nodeId, string? markdown)
    {
        string text = Normalize(markdown);
        var passages = new List<GeometricMemoryPassage>();
        if (string.IsNullOrWhiteSpace(text))
        {
            passages.Add(Create(nodeId, 0, string.Empty, 0, 0, string.Empty));
            return passages;
        }

        var blocks = ReadBlocks(text);
        int index = 0;
        int start = blocks[0].Start;
        int end = blocks[0].Start;
        string heading = blocks[0].Heading;
        bool open = false;

        void Flush()
        {
            if (!open)
            {
                return;
            }

            int length = Math.Max(0, end - start);
            string body = length == 0 ? string.Empty : text.Substring(start, Math.Min(length, text.Length - start));
            passages.Add(Create(nodeId, index++, heading, start, body.Length, body));
            open = false;
        }

        foreach (var block in blocks)
        {
            if (block.End - block.Start > TargetChars)
            {
                Flush();
                foreach (var piece in SplitOversized(text, block))
                {
                    passages.Add(Create(nodeId, index++, block.Heading, piece.Start, piece.Length, piece.Text));
                }

                start = block.End;
                end = block.End;
                heading = block.Heading;
                continue;
            }

            if (open &&
                (!string.Equals(heading, block.Heading, StringComparison.Ordinal) ||
                 (block.End - start > TargetChars && end - start >= MinChars)))
            {
                Flush();
            }

            if (!open)
            {
                start = block.Start;
                heading = block.Heading;
                open = true;
            }

            end = block.End;
        }

        Flush();
        if (passages.Count == 0)
        {
            passages.Add(Create(nodeId, 0, string.Empty, 0, text.Length, text));
        }

        return passages;
    }

    public static string FocusLongQuery(
        string queryText,
        string? mentionText,
        IReadOnlyDictionary<string, double> idf)
    {
        string focused = queryText ?? string.Empty;
        if (focused.Length > LongQueryChars)
        {
            var ranked = Split("query", focused)
                .Select(p => (Passage: p, Score: Distinctiveness(p.Tf, idf)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Passage.Start)
                .Take(3)
                .Select(x => Slice(focused, x.Passage.Start, x.Passage.Length))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            if (ranked.Count > 0)
            {
                focused = string.Join("\n\n", ranked);
            }
        }

        if (string.IsNullOrWhiteSpace(mentionText))
        {
            return focused;
        }

        return mentionText.Trim() + "\n" + mentionText.Trim() + "\n" + mentionText.Trim() + "\n" + focused;
    }

    public static string Slice(string normalizedMarkdown, int start, int length)
    {
        if (string.IsNullOrEmpty(normalizedMarkdown) || length <= 0)
        {
            return string.Empty;
        }

        start = Math.Clamp(start, 0, normalizedMarkdown.Length);
        length = Math.Clamp(length, 0, normalizedMarkdown.Length - start);
        return normalizedMarkdown.Substring(start, length).Trim();
    }

    public static List<string> SharedTerms(
        IReadOnlyDictionary<string, double> queryTf,
        IReadOnlyDictionary<string, double> passageTf,
        IReadOnlyDictionary<string, double> idf,
        int max = 8)
    {
        return queryTf.Keys
            .Where(passageTf.ContainsKey)
            .Select(term => (term, Score: (idf.TryGetValue(term, out double value) ? value : 1.0)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.term, StringComparer.Ordinal)
            .Take(Math.Max(1, max))
            .Select(x => x.term)
            .ToList();
    }

    public static string OriginLabel(GeometricMemoryNode node, ArticlePublication? publication = null)
    {
        if (publication is not null)
        {
            return "the author's own published post, not independent proof";
        }

        string created = string.IsNullOrWhiteSpace(node.CreatedBy) ? LibraryCreatedBy.User : node.CreatedBy.Trim();
        bool modelMade = node.Kind is LibraryItemKind.Research
            or LibraryItemKind.RedTeam
            or LibraryItemKind.Summarize
            or LibraryItemKind.Discuss
            or LibraryItemKind.Blog
            || created is LibraryCreatedBy.Research
                or LibraryCreatedBy.RedTeam
                or LibraryCreatedBy.Summarize
                or LibraryCreatedBy.Discuss
                or LibraryCreatedBy.Blog
                or LibraryCreatedBy.Memory;
        return modelMade ? "model-made (" + node.Kind + ", " + created + ")" : "source (" + node.Kind + ", " + created + ")";
    }

    /// <summary>A published post is the author's own word, so it never stands behind a source because of what it is.</summary>
    public static bool IsOriginalSource(GeometricMemoryNode node, ArticlePublication? publication = null) =>
        publication is not null || OriginLabel(node).StartsWith("source", StringComparison.Ordinal);

    private static double Distinctiveness(
        IReadOnlyDictionary<string, double> tf,
        IReadOnlyDictionary<string, double> idf)
    {
        double score = 0;
        foreach (var pair in tf)
        {
            double weight = idf.TryGetValue(pair.Key, out double value) ? value : 1.0;
            score += pair.Value * weight;
        }

        return score;
    }

    private static GeometricMemoryPassage Create(
        string nodeId,
        int ordinal,
        string heading,
        int start,
        int length,
        string body) =>
        new()
        {
            Id = nodeId + "#" + ordinal,
            NodeId = nodeId,
            Heading = heading ?? string.Empty,
            Start = start,
            Length = length,
            Tf = GeometricMemoryMath.BuildMemoryTermFrequency(body, null, out double total),
            TermTotal = total,
        };

    private static List<(int Start, int Length, string Text)> SplitOversized(string text, Block block)
    {
        string body = text.Substring(block.Start, block.End - block.Start);
        var chunks = TextChunker.Split(body, TargetChars, overlap: 80);
        var pieces = new List<(int Start, int Length, string Text)>();
        int searchFrom = 0;
        foreach (string chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk))
            {
                continue;
            }

            int found = body.IndexOf(chunk, searchFrom, StringComparison.Ordinal);
            if (found < 0)
            {
                found = body.IndexOf(chunk, StringComparison.Ordinal);
            }

            if (found < 0)
            {
                found = searchFrom;
            }

            int start = block.Start + found;
            pieces.Add((start, chunk.Length, chunk));
            searchFrom = Math.Min(body.Length, found + Math.Max(1, chunk.Length - 80));
        }

        if (pieces.Count == 0)
        {
            pieces.Add((block.Start, body.Length, body));
        }

        return pieces;
    }

    private static List<Block> ReadBlocks(string text)
    {
        var blocks = new List<Block>();
        var headingStack = new List<string>();
        int pos = 0;
        int blockStart = 0;
        bool inBlock = false;

        void Close(int end)
        {
            if (!inBlock)
            {
                return;
            }

            if (end > blockStart)
            {
                blocks.Add(new Block(blockStart, end, CurrentHeading(headingStack)));
            }

            inBlock = false;
        }

        while (pos <= text.Length)
        {
            int nl = pos < text.Length ? text.IndexOf('\n', pos) : -1;
            int lineEnd = nl < 0 ? text.Length : nl;
            string line = pos < text.Length ? text[pos..lineEnd] : string.Empty;
            bool last = nl < 0;
            string trimmed = line.Trim();

            if (trimmed.StartsWith('#'))
            {
                Close(pos);
                ApplyHeading(headingStack, trimmed);
                blockStart = pos;
                inBlock = true;
                Close(last ? text.Length : lineEnd + 1);
            }
            else if (trimmed.Length == 0)
            {
                Close(pos);
            }
            else
            {
                if (!inBlock)
                {
                    blockStart = pos;
                    inBlock = true;
                }
            }

            if (last)
            {
                Close(text.Length);
                break;
            }

            pos = lineEnd + 1;
        }

        if (blocks.Count == 0)
        {
            blocks.Add(new Block(0, text.Length, string.Empty));
        }

        return blocks;
    }

    private static void ApplyHeading(List<string> stack, string line)
    {
        int level = 0;
        while (level < line.Length && line[level] == '#')
        {
            level++;
        }

        string title = line[level..].Trim();
        if (level <= 0 || title.Length == 0)
        {
            return;
        }

        while (stack.Count >= level)
        {
            stack.RemoveAt(stack.Count - 1);
        }

        while (stack.Count < level - 1)
        {
            stack.Add(string.Empty);
        }

        stack.Add(title);
    }

    private static string CurrentHeading(List<string> stack) =>
        string.Join(" / ", stack.Where(s => !string.IsNullOrWhiteSpace(s)));

    private readonly record struct Block(int Start, int End, string Heading);
}
