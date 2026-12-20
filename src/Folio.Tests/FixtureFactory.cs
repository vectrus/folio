using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Folio.Tests;

internal static class FixtureFactory
{
    public static string CreateTextPdf(string directory, string fileName, string text)
    {
        string path = Path.Combine(directory, fileName);
        File.WriteAllBytes(path, BuildMinimalPdf(text));
        return path;
    }

    public static string CreateEmptyTextPdf(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        // Valid PDF with a page but no text-showing operators.
        File.WriteAllBytes(path, BuildMinimalPdf(textContent: null));
        return path;
    }

    public static string CreateDocx(string directory, string fileName, string paragraphText)
    {
        string path = Path.Combine(directory, fileName);
        using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var mainPart = document.AddMainDocumentPart();
        mainPart.Document = new Document(
            new Body(
                new Paragraph(
                    new Run(
                        new Text(paragraphText)))));
        mainPart.Document.Save();
        return path;
    }

    /// <summary>
    /// Builds a minimal PDF 1.4 file. When <paramref name="textContent"/> is null,
    /// the content stream has no Tj operators (image-only / empty text layer).
    /// </summary>
    public static byte[] BuildMinimalPdf(string? textContent)
    {
        string streamBody = textContent is null
            ? "BT\nET\n"
            : $"BT\n/F1 12 Tf\n72 720 Td\n({EscapePdfString(textContent)}) Tj\nET\n";

        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
            "/Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n",
            $"4 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(streamBody)} >>\nstream\n{streamBody}endstream\nendobj\n",
            "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n",
        };

        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");
        var offsets = new List<int> { 0 };

        foreach (string obj in objects)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(obj);
        }

        int xrefOffset = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append($"xref\n0 {objects.Count + 1}\n");
        builder.Append("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
        {
            builder.Append($"{offsets[i]:D10} 00000 n \n");
        }

        builder.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\n");
        builder.Append($"startxref\n{xrefOffset}\n%%EOF\n");

        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    /// <summary>
    /// Image-only PDF page (US Letter, 612 pt wide) holding one white gray image that is
    /// <paramref name="widthPx"/> pixels wide, so its effective resolution is widthPx / 8.5 dpi.
    /// </summary>
    public static string CreateImagePdf(string directory, string fileName, int widthPx, int rotate = 0)
    {
        const int heightPx = 2;
        string hex = new string('F', widthPx * heightPx * 2) + ">";
        string content = "q 612 0 0 792 0 0 cm /Im0 Do Q\n";

        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
            (rotate == 0 ? string.Empty : $"/Rotate {rotate} ") +
            "/Contents 4 0 R /Resources << /XObject << /Im0 5 0 R >> >> >>\nendobj\n",
            $"4 0 obj\n<< /Length {content.Length} >>\nstream\n{content}endstream\nendobj\n",
            $"5 0 obj\n<< /Type /XObject /Subtype /Image /Width {widthPx} /Height {heightPx} " +
            "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode " +
            $"/Length {hex.Length} >>\nstream\n{hex}\nendstream\nendobj\n",
        };

        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (string obj in objects)
        {
            offsets.Add(builder.Length);
            builder.Append(obj);
        }

        int xref = builder.Length;
        builder.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            builder.Append($"{offset:D10} 00000 n \n");
        }

        builder.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        string path = Path.Combine(directory, fileName);
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(builder.ToString()));
        return path;
    }

    private static string EscapePdfString(string text)
    {
        return text
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }
}
