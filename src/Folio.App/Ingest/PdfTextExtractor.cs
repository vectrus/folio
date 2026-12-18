using System.Text;
using UglyToad.PdfPig;

namespace Folio.App.Ingest;

/// <summary>
/// Extracts the PDF text layer only (no OCR).
/// </summary>
public static class PdfTextExtractor
{
    public static string Extract(string path)
    {
        var builder = new StringBuilder();

        using var document = PdfDocument.Open(path);
        foreach (var page in document.GetPages())
        {
            string pageText = page.Text ?? string.Empty;
            if (pageText.Length == 0)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }

            builder.Append(pageText.TrimEnd());
        }

        return builder.ToString().Trim();
    }

    public static int CountNonWhitespace(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int count = 0;
        foreach (char c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                count++;
            }
        }

        return count;
    }
}
