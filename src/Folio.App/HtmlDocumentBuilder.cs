using System.IO;
using System.Net;

namespace Folio.App;

/// <summary>
/// Combines the rendered markdown HTML (or an error message) with the
/// bundled HTML shell (Assets/template.html), which references the
/// vendored github-markdown.css and highlight.js assets via the
/// "Folio.assets" virtual host.
/// </summary>
public static class HtmlDocumentBuilder
{
    private const string ContentPlaceholder = "<!--CONTENT-->";
    private const string BasePlaceholder = "<!--BASE-->";

    public static string BuildContentPage(string templatePath, string bodyHtml, string baseHref)
    {
        string template = File.ReadAllText(templatePath);
        string baseTag = $"<base href=\"{WebUtility.HtmlEncode(baseHref)}\" />";
        return template
            .Replace(BasePlaceholder, baseTag)
            .Replace(ContentPlaceholder, bodyHtml);
    }

    public static string BuildErrorPage(string templatePath, string title, string message)
    {
        string template = File.ReadAllText(templatePath);
        string errorHtml =
            "<div class=\"Folio-error\">" +
            $"<h1>{WebUtility.HtmlEncode(title)}</h1>" +
            $"<p>{WebUtility.HtmlEncode(message)}</p>" +
            "</div>";

        return template
            .Replace(BasePlaceholder, string.Empty)
            .Replace(ContentPlaceholder, errorHtml);
    }
}
