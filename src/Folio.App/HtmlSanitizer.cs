using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Folio.App;

/// <summary>
/// Keeps the ordinary HTML that Markdown documents use (tables, details, images) and drops everything
/// that can run or load something else. Imported pages are not trusted, and the preview may not act on them.
/// </summary>
public static class HtmlSanitizer
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "article", "aside", "b", "bdi", "bdo", "blockquote", "br", "caption", "center", "cite", "code",
        "col", "colgroup", "dd", "del", "details", "dfn", "div", "dl", "dt", "em", "figcaption", "figure",
        "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "i", "img", "input", "ins", "kbd", "li",
        "main", "mark", "nav", "ol", "p", "picture", "pre", "q", "rp", "rt", "ruby", "s", "samp", "section",
        "small", "span", "strong", "sub", "summary", "sup", "table", "tbody", "td", "tfoot", "th", "thead",
        "time", "tr", "tt", "u", "ul", "var", "wbr",
    };

    /// <summary>Removed together with everything inside them.</summary>
    private static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "template", "noscript",
        "link", "meta", "base", "svg", "math", "textarea", "select", "button", "title", "head", "audio", "video",
    };

    private static readonly HashSet<string> Attributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "abbr", "align", "alt", "checked", "cite", "class", "colspan", "datetime", "dir", "disabled", "headers",
        "height", "href", "id", "lang", "open", "reversed", "rowspan", "scope", "span", "src", "start", "title",
        "type", "valign", "value", "width",
    };

    public static string Clean(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var parser = new HtmlParser();
        using var document = parser.ParseDocument("<!DOCTYPE html><html><body></body></html>");
        IElement host = document.CreateElement("div");
        host.InnerHtml = html;
        CleanChildren(host);
        return host.InnerHtml;
    }

    private static void CleanChildren(INode parent)
    {
        foreach (INode node in parent.ChildNodes.ToArray())
        {
            if (node is IText)
            {
                continue;
            }

            if (node is not IElement element || Dropped.Contains(element.LocalName))
            {
                parent.RemoveChild(node);
                continue;
            }

            CleanChildren(element);
            if (!Allowed.Contains(element.LocalName))
            {
                foreach (INode child in element.ChildNodes.ToArray())
                {
                    parent.InsertBefore(child, element);
                }

                parent.RemoveChild(element);
                continue;
            }

            CleanAttributes(element);
        }
    }

    private static void CleanAttributes(IElement element)
    {
        foreach (IAttr attribute in element.Attributes.ToArray())
        {
            string name = attribute.Name;
            bool keep = Attributes.Contains(name);
            if (keep && (name.Equals("href", StringComparison.OrdinalIgnoreCase) ||
                         name.Equals("src", StringComparison.OrdinalIgnoreCase) ||
                         name.Equals("cite", StringComparison.OrdinalIgnoreCase)))
            {
                keep = IsSafeUrl(attribute.Value, image: name.Equals("src", StringComparison.OrdinalIgnoreCase));
            }

            if (!keep)
            {
                // Table alignment is the one style that Markdown itself produces.
                if (name.Equals("style", StringComparison.OrdinalIgnoreCase) &&
                    attribute.Value.Trim().TrimEnd(';').Replace(" ", string.Empty).ToLowerInvariant()
                        is "text-align:left" or "text-align:right" or "text-align:center")
                {
                    continue;
                }

                element.RemoveAttribute(name);
            }
        }

        if (element.LocalName == "input")
        {
            if (!string.Equals(element.GetAttribute("type"), "checkbox", StringComparison.OrdinalIgnoreCase))
            {
                element.Remove();
                return;
            }

            element.SetAttribute("disabled", "disabled");
        }
    }

    private static bool IsSafeUrl(string? value, bool image)
    {
        // Browsers ignore control characters and spaces inside a scheme, so "java\nscript:" still runs.
        string url = new((value ?? string.Empty).Where(c => c > ' ').ToArray());
        int colon = url.IndexOf(':');
        int end = url.IndexOfAny(['/', '?', '#']);
        if (colon < 0 || (end >= 0 && end < colon))
        {
            return true;
        }

        string scheme = url[..colon].ToLowerInvariant();
        return scheme switch
        {
            "http" or "https" => true,
            "mailto" => !image,
            "data" => image && url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) &&
                      !url.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }
}
