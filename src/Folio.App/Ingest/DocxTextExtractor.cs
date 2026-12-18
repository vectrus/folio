using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Folio.App.Ingest;

/// <summary>
/// Extracts DOCX as Markdown-ish plain text. Prefers Pandoc when available.
/// </summary>
public static class DocxTextExtractor
{
    public static async Task<string> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        if (PandocConverter.IsAvailable())
        {
            var pandoc = await PandocConverter.ConvertFileToMarkdownAsync(path, cancellationToken);
            if (pandoc.Success && !string.IsNullOrWhiteSpace(pandoc.Markdown))
            {
                return pandoc.Markdown!.Trim();
            }
        }

        return ExtractWithOpenXml(path);
    }

    public static string ExtractWithOpenXml(string path)
    {
        using var document = WordprocessingDocument.Open(path, isEditable: false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();

        foreach (var paragraph in body.Elements<Paragraph>())
        {
            string line = paragraph.InnerText ?? string.Empty;
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.Append(line);
        }

        return builder.ToString().Trim();
    }
}
