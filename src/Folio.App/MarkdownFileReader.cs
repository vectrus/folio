using System.IO;
using System.Text;

namespace Folio.App;

/// <summary>
/// Shared Markdown file reading with encoding detection and binary sniffing.
/// </summary>
public static class MarkdownFileReader
{
    public sealed class NotMarkdownFileException(string detectedFormat)
        : Exception($"This looks like {detectedFormat}, not a Markdown file.")
    {
        public string DetectedFormat { get; } = detectedFormat;
    }

    public static async Task<string> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        Exception? last = null;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                byte[] bytes;
                await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                await using (var memory = new MemoryStream())
                {
                    await stream.CopyToAsync(memory, cancellationToken);
                    bytes = memory.ToArray();
                }

                string? binaryFormat = BinarySniffer.DetectBinaryFormat(bytes);
                if (binaryFormat is not null)
                {
                    throw new NotMarkdownFileException(binaryFormat);
                }

                return DecodeText(bytes);
            }
            catch (IOException ex)
            {
                last = ex;
                await Task.Delay(100, cancellationToken);
            }
        }

        throw last ?? new IOException($"Unable to read \"{path}\".");
    }

    public static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
