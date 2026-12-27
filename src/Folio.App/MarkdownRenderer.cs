using Markdig;

namespace Folio.App;

/// <summary>
/// Converts Markdown source text into an HTML fragment using Markdig with
/// the full set of "advanced" GFM-style extensions (tables, task lists,
/// footnotes, strikethrough, autolinks, etc). The result is cleaned, because
/// a document may come from a web page.
/// </summary>
public static class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public static string ToHtml(string markdown)
    {
        return HtmlSanitizer.Clean(Markdig.Markdown.ToHtml(markdown ?? string.Empty, Pipeline));
    }
}
