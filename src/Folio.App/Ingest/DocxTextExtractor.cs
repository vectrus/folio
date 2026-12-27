using System.Text;
using DocumentFormat.OpenXml;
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
        AppendBlocks(builder, body);
        return builder.ToString().Trim();
    }

    private static void AppendBlocks(StringBuilder builder, OpenXmlElement parent)
    {
        foreach (OpenXmlElement block in parent.ChildElements)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    if (builder.Length > 0)
                    {
                        builder.AppendLine();
                    }

                    builder.Append(HeadingMarks(paragraph)).Append(TextOf(paragraph));
                    break;
                case Table table:
                    AppendTable(builder, table);
                    break;
                case SdtBlock { SdtContentBlock: { } content }:
                    AppendBlocks(builder, content);
                    break;
            }
        }
    }

    private static string HeadingMarks(Paragraph paragraph)
    {
        string style = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? string.Empty;
        string digits = style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) ? style[7..]
            : style.StartsWith("Kop", StringComparison.OrdinalIgnoreCase) ? style[3..]
            : string.Empty;
        return int.TryParse(digits, out int level) && level is >= 1 and <= 6
            ? new string('#', level) + " "
            : string.Empty;
    }

    private static void AppendTable(StringBuilder builder, Table table)
    {
        var rows = table.Elements<TableRow>()
            .Select(row => row.Elements<TableCell>()
                .Select(cell => string.Join(" ", cell.Descendants<Paragraph>().Select(TextOf))
                    .Replace("|", "\\|")
                    .Trim())
                .ToList())
            .Where(cells => cells.Count > 0)
            .ToList();
        if (rows.Count == 0)
        {
            return;
        }

        int columns = rows.Max(cells => cells.Count);
        builder.AppendLine();
        builder.AppendLine();
        for (int i = 0; i < rows.Count; i++)
        {
            var cells = rows[i].Concat(Enumerable.Repeat(string.Empty, columns - rows[i].Count));
            builder.Append("| ").Append(string.Join(" | ", cells)).AppendLine(" |");
            if (i == 0)
            {
                builder.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", columns))).AppendLine();
            }
        }
    }

    /// <summary>Keeps line breaks and tabs, which InnerText joins together.</summary>
    private static string TextOf(Paragraph paragraph)
    {
        var text = new StringBuilder();
        foreach (OpenXmlElement part in paragraph.Descendants())
        {
            switch (part)
            {
                case Text run:
                    text.Append(run.Text);
                    break;
                case TabChar or Break:
                    text.Append(' ');
                    break;
            }
        }

        return text.ToString();
    }
}
