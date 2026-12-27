using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Folio.App.Ingest;

/// <summary>
/// Opens PDFs with fonts that PdfPig cannot read. Some programs embed a PostScript font inside an
/// OpenType file, which the PDF standard allows and PdfPig refuses. The font itself is a part of that
/// file, so a copy in memory gets only that part. The file on disk is never changed.
/// </summary>
internal static class PdfFontRepair
{
    /// <summary>
    /// Reads the file normally first, then with repaired fonts, and at last without the fonts that
    /// still fail. <paramref name="read"/> says what to take from the document; its second argument is false
    /// when the text of a font is missing.
    /// </summary>
    public static T Read<T>(string path, Func<PdfDocument, bool, T> read)
    {
        try
        {
            using var document = PdfDocument.Open(path);
            return read(document, true);
        }
        catch (Exception ex) when (IsFontProblem(ex))
        {
            CrashLog.Write("PDF font, trying a repaired copy: " + Path.GetFileName(path), ex);
        }

        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            if (UnwrapOpenTypeFonts(bytes) is { } repaired)
            {
                using var document = PdfDocument.Open(repaired);
                return read(document, true);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write("PDF font repair: " + Path.GetFileName(path), ex);
        }

        using var partial = PdfDocument.Open(bytes, new ParsingOptions { SkipMissingFonts = true });
        return read(partial, false);
    }

    private static bool IsFontProblem(Exception ex) =>
        ex is NotSupportedException ||
        (ex.StackTrace?.Contains("PdfFonts", StringComparison.Ordinal) ?? false) ||
        (ex.StackTrace?.Contains("PdfPig.Fonts", StringComparison.Ordinal) ?? false);

    /// <summary>
    /// Adds the bare font as a newer version of the same object, the way PDF programs save a change:
    /// at the end of the file, with a small table that points to it. Null when there is nothing to repair.
    /// </summary>
    internal static byte[]? UnwrapOpenTypeFonts(byte[] pdf)
    {
        var fonts = new SortedDictionary<long, (IndirectReference Reference, byte[] Font)>();
        IndirectReference root;
        long highest;
        using (var document = PdfDocument.Open(pdf))
        {
            if (document.IsEncrypted)
            {
                return null;
            }

            var table = document.Structure.CrossReferenceTable;
            root = table.Trailer.Root;
            highest = table.ObjectOffsets.Keys.Max(k => k.ObjectNumber);
            foreach (IndirectReference key in table.ObjectOffsets.Keys)
            {
                if (TryGet(document, key) is DictionaryToken descriptor &&
                    descriptor.TryGet(NameToken.Create("FontFile3"), out IToken? file) &&
                    file is IndirectReferenceToken reference &&
                    TryGet(document, reference.Data) is StreamToken stream &&
                    ReadStream(stream) is { } data &&
                    FindFontTable(data) is { } font)
                {
                    fonts[reference.Data.ObjectNumber] = (reference.Data, font);
                }
            }
        }

        return fonts.Count == 0 ? null : Append(pdf, fonts.Values, root, highest + 1);
    }

    private static IToken? TryGet(PdfDocument document, IndirectReference reference)
    {
        try
        {
            return document.Structure.GetObject(reference)?.Data;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // One unreadable object must not stop the search for fonts.
            return null;
        }
    }

    private static byte[]? ReadStream(StreamToken stream)
    {
        byte[] data = stream.Data.ToArray();
        if (!stream.StreamDictionary.TryGet(NameToken.Create("Filter"), out IToken? filter))
        {
            return data;
        }

        if (filter is ArrayToken { Length: 1 } list)
        {
            filter = list.Data[0];
        }

        if (filter is not NameToken { Data: "FlateDecode" })
        {
            return null;
        }

        using var source = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var result = new MemoryStream();
        source.CopyTo(result);
        return result.ToArray();
    }

    /// <summary>The "CFF " table of an OpenType file.</summary>
    private static byte[]? FindFontTable(byte[] data)
    {
        if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("OTTO"u8))
        {
            return null;
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        for (int i = 0; i < count && 28 + (i * 16) <= data.Length; i++)
        {
            ReadOnlySpan<byte> entry = data.AsSpan(12 + (i * 16), 16);
            if (entry[..4].SequenceEqual("CFF "u8))
            {
                long offset = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                long length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
                return offset + length <= data.Length ? data.AsSpan((int)offset, (int)length).ToArray() : null;
            }
        }

        return null;
    }

    private static byte[] Append(
        byte[] pdf,
        IEnumerable<(IndirectReference Reference, byte[] Font)> fonts,
        IndirectReference root,
        long size)
    {
        using var output = new MemoryStream(pdf.Length + 65_536);
        void Write(FormattableString text) => output.Write(Encoding.ASCII.GetBytes(text.ToString(CultureInfo.InvariantCulture)));

        output.Write(pdf);
        Write($"\n");
        var entries = new List<(IndirectReference Reference, long Offset)>();
        foreach (var (reference, font) in fonts)
        {
            entries.Add((reference, output.Position));
            Write($"{reference.ObjectNumber} {reference.Generation} obj\n<< /Subtype /CIDFontType0C /Length {font.Length} >>\nstream\n");
            output.Write(font);
            Write($"\nendstream\nendobj\n");
        }

        long table = output.Position;
        Write($"xref\n");
        foreach (var (reference, offset) in entries)
        {
            Write($"{reference.ObjectNumber} 1\n{offset:0000000000} {reference.Generation:00000} n \n");
        }

        Write($"trailer\n<< /Size {size} /Root {root.ObjectNumber} {root.Generation} R /Prev {LastTable(pdf)} >>\n");
        Write($"startxref\n{table}\n%%EOF\n");
        return output.ToArray();
    }

    private static long LastTable(byte[] pdf)
    {
        int start = pdf.AsSpan().LastIndexOf("startxref"u8);
        if (start < 0)
        {
            throw new InvalidDataException("This PDF has no object table to add to.");
        }

        string tail = Encoding.ASCII.GetString(pdf, start + 9, Math.Min(40, pdf.Length - start - 9));
        return long.Parse(new string(tail.TrimStart().TakeWhile(char.IsAsciiDigit).ToArray()), CultureInfo.InvariantCulture);
    }
}
