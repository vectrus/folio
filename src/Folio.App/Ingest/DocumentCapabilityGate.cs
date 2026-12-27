using System.IO;

namespace Folio.App.Ingest;

/// <summary>
/// Cheap pre-checks before ingest work. OCR is not available for image-only PDFs.
/// </summary>
public static class DocumentCapabilityGate
{
    public const int MinimumPdfNonWhitespaceChars = 40;

    public const string PdfNoTextLayerMessage =
        "This PDF has no usable text layer (image-only or empty text). OCR is not available (OCRmyPDF is not installed or is turned off), so the document cannot be imported. " +
        "To import scanned PDFs, install OCRmyPDF and Tesseract (see Help → Setup check, or docs/OCR-SETUP.md), then import again.";

    public static SourceKind Classify(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".md" or ".markdown" => SourceKind.Markdown,
            ".docx" => SourceKind.Docx,
            ".pdf" => SourceKind.Pdf,
            _ => SourceKind.Unsupported,
        };
    }

    public static async Task<CapabilityCheckResult> CheckAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return CapabilityCheckResult.Fail(SourceKind.Unsupported, "No file path was provided.");
        }

        if (!File.Exists(path))
        {
            return CapabilityCheckResult.Fail(SourceKind.Unsupported, $"File not found:\n{path}");
        }

        SourceKind kind = Classify(path);
        return kind switch
        {
            SourceKind.Markdown => CheckMarkdown(path),
            SourceKind.Docx => await CheckDocxAsync(path, cancellationToken),
            SourceKind.Pdf => CheckPdf(path),
            _ => CapabilityCheckResult.Fail(
                SourceKind.Unsupported,
                $"Unsupported file type \"{Path.GetExtension(path)}\". Open Markdown (.md), Word (.docx), or PDF (.pdf)."),
        };
    }

    /// <summary>
    /// Capability check for http(s)/file URLs and YouTube (captions required).
    /// </summary>
    public static Task<CapabilityCheckResult> CheckUrlAsync(
        string url,
        IYoutubeTranscriptProvider? youtube = null,
        IWebPageFetcher? web = null,
        CancellationToken cancellationToken = default) =>
        UrlIngestService.CheckAsync(url, youtube, web, cancellationToken);

    private static CapabilityCheckResult CheckMarkdown(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            string? binaryFormat = BinarySniffer.DetectBinaryFormat(bytes);
            if (binaryFormat is not null)
            {
                return CapabilityCheckResult.Fail(
                    SourceKind.Markdown,
                    $"This looks like {binaryFormat}, not a Markdown file.");
            }

            return CapabilityCheckResult.Ok(SourceKind.Markdown);
        }
        catch (Exception ex)
        {
            return CapabilityCheckResult.Fail(SourceKind.Markdown, $"Could not read the file:\n{ex.Message}");
        }
    }

    private static async Task<CapabilityCheckResult> CheckDocxAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            string text = await DocxTextExtractor.ExtractAsync(path, cancellationToken);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return CapabilityCheckResult.Ok(SourceKind.Docx);
            }

            if (PandocConverter.IsAvailable())
            {
                // ExtractAsync already tried Pandoc; empty means nothing usable.
                return CapabilityCheckResult.Fail(
                    SourceKind.Docx,
                    "This Word document appears to contain no extractable text.");
            }

            // Open XML path returned empty and Pandoc is missing — still fail clearly.
            return CapabilityCheckResult.Fail(
                SourceKind.Docx,
                "This Word document appears to contain no extractable text. Install Pandoc for better DOCX conversion.");
        }
        catch (Exception ex)
        {
            return CapabilityCheckResult.Fail(
                SourceKind.Docx,
                $"Could not open this Word document:\n{ex.Message}");
        }
    }

    private static CapabilityCheckResult CheckPdf(string path)
    {
        try
        {
            string text = PdfTextExtractor.Extract(path);
            int usable = PdfTextExtractor.CountNonWhitespace(text);
            if (usable < MinimumPdfNonWhitespaceChars)
            {
                return CapabilityCheckResult.Fail(SourceKind.Pdf, PdfNoTextLayerMessage);
            }

            return CapabilityCheckResult.Ok(SourceKind.Pdf);
        }
        catch (Exception ex)
        {
            return CapabilityCheckResult.Fail(
                SourceKind.Pdf,
                $"Could not read this PDF:\n{ex.Message}");
        }
    }
}
