using System.IO;

namespace Folio.App.Ingest;

/// <summary>
/// Gates a path, extracts Markdown/plain text, and returns provenance for the UI.
/// </summary>
public static class DocumentIngestService
{
    public static async Task<DocumentIngestResult> IngestAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        string fileName = Path.GetFileName(path);
        SourceKind kind = DocumentCapabilityGate.Classify(path);

        CapabilityCheckResult gate = await DocumentCapabilityGate.CheckAsync(path, cancellationToken);
        if (!gate.Capable)
        {
            return DocumentIngestResult.Fail(gate.SourceKind, gate.Message, fileName);
        }

        try
        {
            string markdown = kind switch
            {
                SourceKind.Markdown => await MarkdownFileReader.ReadAsync(path, cancellationToken),
                SourceKind.Docx => await DocxTextExtractor.ExtractAsync(path, cancellationToken),
                SourceKind.Pdf => PdfTextExtractor.Extract(path),
                _ => throw new InvalidOperationException($"Unexpected source kind: {kind}"),
            };

            if (kind == SourceKind.Pdf &&
                PdfTextExtractor.CountNonWhitespace(markdown) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars)
            {
                return DocumentIngestResult.Fail(
                    SourceKind.Pdf,
                    DocumentCapabilityGate.PdfNoTextLayerMessage,
                    fileName);
            }

            if (string.IsNullOrWhiteSpace(markdown))
            {
                return DocumentIngestResult.Fail(
                    kind,
                    "No text could be extracted from this document.",
                    fileName);
            }

            return DocumentIngestResult.Ok(markdown, fileName, kind);
        }
        catch (MarkdownFileReader.NotMarkdownFileException ex)
        {
            return DocumentIngestResult.Fail(SourceKind.Markdown, ex.Message, fileName);
        }
        catch (Exception ex)
        {
            return DocumentIngestResult.Fail(kind, $"Import failed:\n{ex.Message}", fileName);
        }
    }

    public static bool IsImportableExtension(string path)
    {
        SourceKind kind = DocumentCapabilityGate.Classify(path);
        return kind is SourceKind.Docx or SourceKind.Pdf;
    }
}
