using System.IO;
using System.Net;
using System.Text;
using AngleSharp.Html.Parser;

namespace Folio.App.Ingest;

public static class HtmlMainTextExtractor
{
    public static (string? Title, string Text) Extract(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return (null, string.Empty);
        }

        var parser = new HtmlParser();
        var document = parser.ParseDocument(html);

        foreach (var node in document.QuerySelectorAll("script, style, noscript, svg, iframe"))
        {
            node.Remove();
        }

        string? title = document.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            title = document.QuerySelector("h1")?.TextContent?.Trim();
        }

        var root = document.QuerySelector("article")
                   ?? document.QuerySelector("main")
                   ?? document.Body;

        string raw = root?.TextContent ?? string.Empty;
        string text = NormalizeWhitespace(raw);
        return (string.IsNullOrWhiteSpace(title) ? null : WebUtility.HtmlDecode(title), text);
    }

    private static string NormalizeWhitespace(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        bool pendingBlank = false;
        using var reader = new StringReader(raw);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = CollapseSpaces(line);
            if (trimmed.Length == 0)
            {
                pendingBlank = builder.Length > 0;
                continue;
            }

            if (pendingBlank)
            {
                builder.AppendLine();
                pendingBlank = false;
            }

            builder.AppendLine(trimmed);
        }

        return builder.ToString().Trim();
    }

    private static string CollapseSpaces(string line)
    {
        var sb = new StringBuilder(line.Length);
        bool space = false;
        foreach (char c in line)
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (space && sb.Length > 0)
            {
                sb.Append(' ');
            }

            space = false;
            sb.Append(c);
        }

        return sb.ToString();
    }
}
