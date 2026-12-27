using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Folio.App.Ingest;

/// <summary>Turns the HTML of one article into Markdown. Menus, forms, and other page parts are left out.</summary>
public static class HtmlToMarkdown
{
    private const string Dropped =
        "script, style, noscript, template, svg, nav, form, button, input, select, textarea, [hidden], [aria-hidden=true], " +
        ".screen-reader-text, .sr-only";

    /// <summary>Class names that sites give to parts around the text, such as share buttons and author boxes.</summary>
    private static readonly HashSet<string> PageParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "after", "author", "author-box", "author-bio", "byline", "cite", "share", "sharing", "sharedaddy", "social", "related",
        "related-posts", "jp-relatedposts", "comments", "comments-area", "toc", "crumbs", "breadcrumbs", "tags", "post-tags",
        "post-navigation", "newsletter", "subscribe", "post-footer", "entry-footer", "entry-meta", "post-meta", "meta",
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "dd", "details", "div", "dl", "dt", "figcaption", "figure", "footer",
        "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "iframe", "li", "main", "ol", "p", "pre", "section", "summary",
        "table", "ul",
    };

    public static string Convert(IElement root, Uri page)
    {
        root = (IElement)root.Clone();
        foreach (IElement part in root.QuerySelectorAll(Dropped).Concat(root.QuerySelectorAll("*").Where(IsPagePart)).ToList())
        {
            part.Remove();
        }

        return Regex.Replace(string.Join("\n\n", BlocksOf(root, page)), @"\n{3,}", "\n\n").Trim();
    }

    private static bool IsPagePart(IElement element) =>
        (element.LocalName is "header" or "footer" && element.Closest("blockquote") is null) ||
        (element.LocalName is "div" or "section" or "aside" or "ul" or "p" && element.ClassList.Any(PageParts.Contains));

    private static List<string> BlocksOf(INode parent, Uri page)
    {
        var blocks = new List<string>();
        var line = new StringBuilder();
        void EndLine()
        {
            string text = Tidy(line.ToString());
            line.Clear();
            if (text.Length > 0)
            {
                blocks.Add(EscapeStart(text));
            }
        }

        foreach (INode node in parent.ChildNodes)
        {
            if (node is not IElement element || (!Blocks.Contains(element.LocalName) && !HoldsBlocks(element)))
            {
                line.Append(Inline(node, page));
                continue;
            }

            EndLine();
            blocks.AddRange(Block(element, page).Where(b => b.Length > 0));
        }

        EndLine();
        return blocks;
    }

    private static bool HoldsBlocks(IElement element) => element.QuerySelectorAll("*").Any(e => Blocks.Contains(e.LocalName));

    private static IEnumerable<string> Block(IElement element, Uri page)
    {
        switch (element.LocalName)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                string heading = Tidy(InlineChildren(element, page)).Replace("\n", " ");
                return heading.Length == 0 ? [] : [new string('#', element.LocalName[1] - '0') + " " + heading];
            case "hr":
                return ["---"];
            case "pre":
                string code = element.TextContent.Replace("\r\n", "\n").Trim('\n');
                string fence = code.Contains("```", StringComparison.Ordinal) ? "````" : "```";
                return code.Trim().Length == 0 ? [] : [$"{fence}\n{code}\n{fence}"];
            case "blockquote" or "aside":
                // A note in the margin is the author's text as well, but not a sentence of the paragraph next to it.
                string quote = string.Join("\n\n", BlocksOf(element, page));
                return quote.Length == 0 ? [] : [Prefix(quote, "> ", "> ")];
            case "ul" or "ol":
                return [List(element, page)];
            case "table":
                return [Table(element, page)];
            case "figcaption":
                string caption = Tidy(InlineChildren(element, page));
                return caption.Length == 0 ? [] : [$"*{caption.Trim('*')}*"];
            case "iframe":
                return Address(element.GetAttribute("src"), page) is { } src ? [$"[{src}]({src})"] : [];
            default:
                return BlocksOf(element, page);
        }
    }

    private static string List(IElement list, Uri page)
    {
        int number = int.TryParse(list.GetAttribute("start"), out int start) ? start : 1;
        var items = new List<string>();
        foreach (IElement item in list.Children.Where(c => c.LocalName == "li"))
        {
            List<string> blocks = BlocksOf(item, page);
            if (blocks.Count == 0)
            {
                continue;
            }

            string mark = list.LocalName == "ol" ? $"{number++}. " : "- ";

            // A nested list follows its item directly; a second paragraph keeps its empty line.
            var text = new StringBuilder(blocks[0]);
            foreach (string block in blocks.Skip(1))
            {
                text.Append(Regex.IsMatch(block, @"\A(- |\d+\. )") ? "\n" : "\n\n").Append(block);
            }

            items.Add(Prefix(text.ToString(), mark, new string(' ', mark.Length)));
        }

        return string.Join("\n", items);
    }

    private static string Table(IElement table, Uri page)
    {
        List<List<string>> rows = table.QuerySelectorAll("tr")
            .Select(row => row.Children.Where(c => c.LocalName is "td" or "th")
                .Select(c => Tidy(InlineChildren(c, page)).Replace("\n", " ").Replace("|", "\\|")).ToList())
            .Where(cells => cells.Count > 0)
            .ToList();
        if (rows.Count == 0)
        {
            return string.Empty;
        }

        int width = rows.Max(r => r.Count);
        string Row(IEnumerable<string> cells) => "| " + string.Join(" | ", cells.Concat(Enumerable.Repeat(string.Empty, width)).Take(width)) + " |";
        return string.Join("\n", [Row(rows[0]), Row(Enumerable.Repeat("---", width)), .. rows.Skip(1).Select(Row)]);
    }

    private static string InlineChildren(INode parent, Uri page) => string.Concat(parent.ChildNodes.Select(n => Inline(n, page)));

    private static string Inline(INode node, Uri page)
    {
        if (node is IText text)
        {
            return Escape(Regex.Replace(text.Data, @"[ \t\r\n\f]+", " "));
        }

        if (node is not IElement element)
        {
            return string.Empty;
        }

        switch (element.LocalName)
        {
            case "br":
                return "  \n";
            case "code" or "kbd" or "samp":
                string code = Regex.Replace(element.TextContent, @"\s+", " ").Trim();
                return code.Length == 0 ? string.Empty : code.Contains('`') ? $"`` {code} ``" : $"`{code}`";
            case "img":
                return Address(element.GetAttribute("src"), page) is { } src
                    ? $"![{Escape(element.GetAttribute("alt") ?? string.Empty)}]({src})"
                    : string.Empty;
        }

        string inner = InlineChildren(element, page);
        return element.LocalName switch
        {
            "em" or "i" => Wrap(inner, "*", "*"),
            "strong" or "b" => Wrap(inner, "**", "**"),
            "del" or "s" => Wrap(inner, "~~", "~~"),
            "sup" or "sub" => Wrap(inner, $"<{element.LocalName}>", $"</{element.LocalName}>"),
            "a" when Address(element.GetAttribute("href"), page) is { } href => Wrap(inner, "[", $"]({href})"),
            _ => inner,
        };
    }

    /// <summary>Markdown does not see "* word*" as emphasis, so spaces go outside the marks.</summary>
    private static string Wrap(string inner, string before, string after)
    {
        string text = inner.Trim();
        return text.Length == 0
            ? inner
            : inner[..(inner.Length - inner.TrimStart().Length)] + before + text + after + inner[inner.TrimEnd().Length..];
    }

    /// <summary>Null for anything that is not a web or mail address.</summary>
    private static string? Address(string? value, Uri page) =>
        !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(page, value.Trim(), out Uri? uri) && uri.Scheme is "http" or "https" or "mailto"
            ? uri.AbsoluteUri.Replace("(", "%28").Replace(")", "%29")
            : null;

    private static string Escape(string text) =>
        Regex.Replace(Regex.Replace(text, @"[\\*`\[\]<]", @"\$0"), @"(?<!\w)_|_(?!\w)", @"\_");

    private static string EscapeStart(string text) =>
        Regex.Replace(Regex.Replace(text, @"\A([#>+-])(?=\s|#)", @"\$1"), @"\A(\d+)([.)])(?=\s)", @"$1\$2");

    private static string Tidy(string text) =>
        Regex.Replace(Regex.Replace(text, @"(?<=\S) {2,}(?=\S)", " "), @"\n +", "\n").Trim();

    private static string Prefix(string text, string first, string rest) =>
        first + text.Replace("\n", "\n" + rest).Replace("\n" + rest + "\n", "\n" + rest.TrimEnd() + "\n");
}
