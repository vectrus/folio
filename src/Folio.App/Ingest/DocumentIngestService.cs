using System.IO;

namespace Folio.App.Ingest;

/// <summary>
/// Gates a path, extracts Markdown/plain text, and returns provenance for the UI.
/// Image-only PDFs are OCR'd only when OCRmyPDF is installed; otherwise they are refused with a reason.
/// </summary>
public static class DocumentIngestService
{
    /// <summary>Test hook: replaces the settings-based OCR engine.</summary>
    internal static IPdfOcrEngine? OcrEngineOverride { get; set; }

    public static Task<DocumentIngestResult> IngestAsync(
        string path,
        CancellationToken cancellationToken = default) =>
        IngestAsync(path, ocr: null, cancellationToken);

    public static async Task<DocumentIngestResult> IngestAsync(
        string path,
        IPdfOcrEngine? ocr,
        CancellationToken cancellationToken = default)
    {
        string fileName = Path.GetFileName(path);
        SourceKind kind = DocumentCapabilityGate.Classify(path);

        CapabilityCheckResult gate = await DocumentCapabilityGate.CheckAsync(path, cancellationToken);
        string? ocrNote = null;
        string? ocrPdfToCleanUp = null;
        string textPath = path;

        try
        {
            if (!gate.Capable)
            {
                if (kind == SourceKind.Pdf &&
                    string.Equals(gate.Message, DocumentCapabilityGate.PdfNoTextLayerMessage, StringComparison.Ordinal))
                {
                    IPdfOcrEngine engine = ocr ?? ResolveDefaultEngine();
                    if (!engine.IsAvailable)
                    {
                        return DocumentIngestResult.Fail(gate.SourceKind, gate.Message, fileName);
                    }

                    OcrOutcome outcome = await engine.OcrAsync(path, cancellationToken);
                    if (!outcome.Success || outcome.OutputPdfPath is null)
                    {
                        return DocumentIngestResult.Fail(
                            SourceKind.Pdf,
                            $"This PDF has no text layer and OCR did not succeed. {outcome.Error}",
                            fileName);
                    }

                    ocrPdfToCleanUp = outcome.OutputPdfPath;
                    textPath = outcome.OutputPdfPath;
                    ocrNote = $"<!-- Text recognised with {engine.Name} (OCR). Check names, numbers, and tables against the original. -->";
                }
                else
                {
                    return DocumentIngestResult.Fail(gate.SourceKind, gate.Message, fileName);
                }
            }

            string markdown = kind switch
            {
                SourceKind.Markdown => await MarkdownFileReader.ReadAsync(path, cancellationToken),
                SourceKind.Docx => await DocxTextExtractor.ExtractAsync(path, cancellationToken),
                SourceKind.Pdf => PdfTextExtractor.Extract(textPath),
                _ => throw new InvalidOperationException($"Unexpected source kind: {kind}"),
            };

            if (kind == SourceKind.Pdf &&
                PdfTextExtractor.CountNonWhitespace(markdown) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars)
            {
                return DocumentIngestResult.Fail(
                    SourceKind.Pdf,
                    ocrNote is null
                        ? DocumentCapabilityGate.PdfNoTextLayerMessage
                        : "OCR ran but found almost no text. The scan may be too faint or the language setting " +
                          "(Settings OcrLanguages, default nld+eng) may be wrong.",
                    fileName);
            }

            if (string.IsNullOrWhiteSpace(markdown))
            {
                return DocumentIngestResult.Fail(
                    kind,
                    "No text could be extracted from this document.",
                    fileName);
            }

            if (ocrNote is not null)
            {
                markdown = ocrNote + "\n\n" + markdown;
            }

            return DocumentIngestResult.Ok(markdown, fileName, kind);
        }
        catch (MarkdownFileReader.NotMarkdownFileException ex)
        {
            return DocumentIngestResult.Fail(SourceKind.Markdown, ex.Message, fileName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DocumentIngestResult.Fail(kind, $"Import failed:\n{ex.Message}", fileName);
        }
        finally
        {
            OcrmypdfEngine.CleanupOutput(ocrPdfToCleanUp);
        }
    }

    private static IPdfOcrEngine ResolveDefaultEngine()
    {
        if (OcrEngineOverride is not null)
        {
            return OcrEngineOverride;
        }

        try
        {
            return OcrmypdfEngine.FromSettings(AppSettings.Load());
        }
        catch
        {
            return new NoOcrEngine();
        }
    }

    public static bool IsImportableExtension(string path)
    {
        SourceKind kind = DocumentCapabilityGate.Classify(path);
        return kind is SourceKind.Docx or SourceKind.Pdf;
    }
}
