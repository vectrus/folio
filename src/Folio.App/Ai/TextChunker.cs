namespace Folio.App.Ai;

/// <summary>
/// Splits long Markdown into sequential chunks under a character budget,
/// with a small overlap so section boundaries are less likely to be lost.
/// </summary>
public static class TextChunker
{
    public static IReadOnlyList<string> Split(string text, int chunkSize, int overlap = 200)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        if (chunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize));
        }

        overlap = Math.Clamp(overlap, 0, Math.Max(0, chunkSize / 4));

        if (text.Length <= chunkSize)
        {
            return [text];
        }

        var chunks = new List<string>();
        int index = 0;
        while (index < text.Length)
        {
            int remaining = text.Length - index;
            int take = Math.Min(chunkSize, remaining);
            int end = index + take;

            // Prefer breaking at a paragraph or line boundary when not the last chunk.
            if (end < text.Length)
            {
                int breakAt = text.LastIndexOf("\n\n", end, take, StringComparison.Ordinal);
                if (breakAt <= index + (chunkSize / 3))
                {
                    breakAt = text.LastIndexOf('\n', end - 1, take - 1);
                }

                if (breakAt > index + (chunkSize / 3))
                {
                    end = breakAt;
                }
            }

            chunks.Add(text[index..end].Trim());
            if (end >= text.Length)
            {
                break;
            }

            int next = Math.Max(end - overlap, index + 1);
            index = next;
        }

        return chunks.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
    }
}
