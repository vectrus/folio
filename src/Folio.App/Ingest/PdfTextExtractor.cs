using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Folio.App.Ingest;

/// <summary>
/// Extracts the PDF text layer only (no OCR). Words, paragraphs, and headings are rebuilt from the glyph
/// positions, because many PDFs contain no space characters (see <see cref="PdfLayoutReader"/>).
/// </summary>
public static class PdfTextExtractor
{
    public const string MissingFontNote =
        "> ⚠️ Folio could not read one of the fonts in this PDF, so some words may be missing. Check this text against the original.";

    public static string Extract(string path)
    {
        var (pages, complete) = PdfFontRepair.Read(path, (document, allFonts) => (
            document.GetPages()
                .Select(page => PdfLayoutReader.BuildLines(page.Letters.Select(ToGlyph)))
                .ToList(),
            allFonts));
        string text = PdfLayoutReader.ToMarkdown(pages).Trim();
        return complete || text.Length == 0 ? text : MissingFontNote + "\n\n" + text;
    }

    /// <summary>Turns the page so that every glyph reads left to right, also for rotated text.</summary>
    private static PdfGlyph ToGlyph(Letter letter)
    {
        double x = letter.StartBaseLine.X, y = letter.StartBaseLine.Y;
        double endX = letter.EndBaseLine.X, endY = letter.EndBaseLine.Y;
        double size = letter.PointSize > 0 ? letter.PointSize : Math.Max(letter.GlyphRectangle.Height, 1);
        double dx = endX - x, dy = endY - y;

        if (Math.Abs(dy) > Math.Abs(dx))
        {
            return dy > 0
                ? new PdfGlyph(letter.Value, y, endY, -x, size)
                : new PdfGlyph(letter.Value, -y, -endY, x, size);
        }

        return dx < 0
            ? new PdfGlyph(letter.Value, -x, -endX, -y, size)
            : new PdfGlyph(letter.Value, x, endX, y, size);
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
