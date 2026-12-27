using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Folio.App.Voice;

/// <summary>Turns Markdown into sentences that make sense when they are read aloud.</summary>
public static class SpeechText
{
    public const int MaxChunk = 450;

    /// <summary>Average speaking speed, for the length shown before starting.</summary>
    private const double CharactersPerMinute = 900;

    /// <summary>Reference lists are for the eye. Reading stops when one of these headings starts.</summary>
    private static readonly HashSet<string> SilentSections = new(StringComparer.OrdinalIgnoreCase)
    {
        "sources", "bronnen", "references", "further reading", "verder lezen", "links", "provenance check", "links to check",
        "bronnenlijst", "literatuur",
    };

    private static readonly Regex Sentence = new(@"(?<=[.!?…][""'”’)]*)\s+", RegexOptions.CultureInvariant);

    public static TimeSpan EstimateLength(string text) =>
        TimeSpan.FromMinutes(text.Length / CharactersPerMinute);

    /// <summary>One entry per heading, paragraph, list item, or quotation.</summary>
    public static IReadOnlyList<string> Paragraphs(string markdown)
    {
        string source = WithoutFrontMatter(markdown ?? string.Empty);
        using IDocument document = new HtmlParser().ParseDocument(MarkdownRenderer.ToHtml(source));
        var spoken = new List<string>();
        int silentLevel = 0;
        foreach (IElement block in document.Body!.QuerySelectorAll("h1,h2,h3,h4,h5,h6,p,li,dt,dd,summary"))
        {
            if (block.Closest("pre,table") is not null || block.Closest("div.footnotes") is not null)
            {
                continue;
            }

            string text = TextOf(block);
            if (block.LocalName is ['h', >= '1' and <= '6'])
            {
                int level = block.LocalName[1] - '0';
                if (silentLevel > 0 && level > silentLevel)
                {
                    continue;
                }

                silentLevel = SilentSections.Contains(text.TrimEnd(':', '.')) ? level : 0;
            }

            if (silentLevel > 0 || text.Length == 0)
            {
                continue;
            }

            spoken.Add(".!?…:;".Contains(text[^1]) ? text : text + ".");
        }

        return spoken;
    }

    /// <summary>
    /// Splits paragraphs into pieces a speech model can handle, at the end of a sentence where possible.
    /// </summary>
    public static IReadOnlyList<string> Chunks(IEnumerable<string> paragraphs)
    {
        var chunks = new List<string>();
        foreach (string paragraph in JoinShort(paragraphs))
        {
            var current = new StringBuilder();
            foreach (string sentence in Sentence.Split(paragraph).SelectMany(s => SplitLong(s)))
            {
                if (current.Length > 0 && current.Length + sentence.Length + 1 > MaxChunk)
                {
                    chunks.Add(current.ToString());
                    current.Clear();
                }

                current.Append(current.Length > 0 ? " " : string.Empty).Append(sentence);
            }

            if (current.Length > 0)
            {
                chunks.Add(current.ToString());
            }
        }

        return chunks;
    }

    /// <summary>
    /// Pieces of a text to record one by one. Short sentences go together, because an example needs
    /// 6 to 10 seconds; long ones are split, because one recording holds at most 20 seconds.
    /// </summary>
    public static IReadOnlyList<string> Passages(string markdown)
    {
        const int enough = 110;
        const int most = 200;
        var passages = new List<string>();
        string current = string.Empty;
        foreach (string sentence in Paragraphs(markdown).SelectMany(p => Sentence.Split(p)).SelectMany(s => SplitLong(s, most)))
        {
            if (current.Length > 0 && (current.Length >= enough || current.Length + sentence.Length + 1 > most))
            {
                passages.Add(current);
                current = string.Empty;
            }

            current = current.Length > 0 ? current + " " + sentence : sentence;
        }

        if (current.Length > 0)
        {
            passages.Add(current);
        }

        return passages.Distinct().ToList();
    }

    /// <summary>Speech models stumble over a few loose words, so a heading is read with what follows it.</summary>
    private static IEnumerable<string> JoinShort(IEnumerable<string> paragraphs)
    {
        string waiting = string.Empty;
        foreach (string paragraph in paragraphs)
        {
            string text = waiting.Length > 0 ? waiting + " " + paragraph : paragraph;
            if (text.Length < 60)
            {
                waiting = text;
                continue;
            }

            waiting = string.Empty;
            yield return text;
        }

        if (waiting.Length > 0)
        {
            yield return waiting;
        }
    }

    private static IEnumerable<string> SplitLong(string sentence, int most = MaxChunk)
    {
        string rest = sentence.Trim();
        while (rest.Length > most)
        {
            int cut = rest.LastIndexOfAny([',', ';', ':'], most - 1) + 1;
            if (cut < most / 3)
            {
                cut = rest.LastIndexOf(' ', most - 1);
            }

            if (cut <= 0)
            {
                cut = most;
            }

            yield return rest[..cut].Trim();
            rest = rest[cut..].Trim();
        }

        if (rest.Length > 0)
        {
            yield return rest;
        }
    }

    private static string TextOf(IElement block)
    {
        var copy = (IElement)block.Clone(deep: true);

        // Nested lists and paragraphs come as blocks of their own.
        foreach (IElement skip in copy.QuerySelectorAll("p,ul,ol,li,pre,table,sup,a.footnote-ref,img,input").ToList())
        {
            skip.Remove();
        }

        string text = copy.TextContent;
        text = Regex.Replace(text, @"https?://(www\.)?([^\s/)]+)\S*", "$2");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private static string WithoutFrontMatter(string markdown)
    {
        string text = markdown.Replace("\r\n", "\n");
        if (!text.StartsWith("---\n", StringComparison.Ordinal))
        {
            return text;
        }

        int end = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        return end < 0 ? text : text[(end + 5)..];
    }
}
