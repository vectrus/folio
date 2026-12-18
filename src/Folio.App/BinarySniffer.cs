namespace Folio.App;

/// <summary>
/// Cheaply distinguishes "this is plain text Folio can render" from
/// "this is some binary format" so opening the wrong kind of file (a Word
/// document, a PDF, an image, ...) via "Open with" produces a friendly
/// message instead of a screen full of decoded-garbage bytes.
/// </summary>
public static class BinarySniffer
{
    /// <summary>
    /// Returns a short, human-readable description of the detected binary
    /// format (e.g. "a Word/Excel/PowerPoint document"), or null if the
    /// content looks like plain text.
    /// </summary>
    public static string? DetectBinaryFormat(byte[] bytes)
    {
        if (StartsWith(bytes, 0x50, 0x4B) && bytes.Length > 2 && (bytes[2] == 3 || bytes[2] == 5 || bytes[2] == 7))
        {
            return "a ZIP-based document (such as a Word, Excel, or PowerPoint file)";
        }

        if (StartsWith(bytes, 0xD0, 0xCF, 0x11, 0xE0))
        {
            return "a legacy Office document (.doc, .xls, or .ppt)";
        }

        if (StartsWith(bytes, 0x25, 0x50, 0x44, 0x46, 0x2D)) // "%PDF-"
        {
            return "a PDF document";
        }

        if (StartsWith(bytes, 0x89, 0x50, 0x4E, 0x47)) // PNG
        {
            return "a PNG image";
        }

        if (StartsWith(bytes, 0xFF, 0xD8, 0xFF)) // JPEG
        {
            return "a JPEG image";
        }

        if (StartsWith(bytes, 0x4D, 0x5A)) // "MZ"
        {
            return "an executable program";
        }

        // Generic fallback: real text, in any of the encodings Folio
        // understands (UTF-8, UTF-16, Windows-1252, ...), essentially never
        // contains NUL bytes and rarely contains other control characters -
        // binary data typically does.
        int sampleSize = Math.Min(bytes.Length, 8000);
        int controlCharCount = 0;

        for (int i = 0; i < sampleSize; i++)
        {
            byte b = bytes[i];

            if (b == 0x00)
            {
                return "a binary file";
            }

            bool isUnexpectedControlChar = b < 0x09 || (b > 0x0D && b < 0x20);
            if (isUnexpectedControlChar)
            {
                controlCharCount++;
            }
        }

        bool looksBinary = sampleSize > 0 && controlCharCount > sampleSize / 20;
        return looksBinary ? "a binary file" : null;
    }

    private static bool StartsWith(byte[] bytes, params byte[] signature)
    {
        if (bytes.Length < signature.Length)
        {
            return false;
        }

        for (int i = 0; i < signature.Length; i++)
        {
            if (bytes[i] != signature[i])
            {
                return false;
            }
        }

        return true;
    }
}
