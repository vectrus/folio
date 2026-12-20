namespace Folio.App.Ingest;

public sealed record DocumentIngestResult(
    bool Success,
    string? Markdown,
    string? SourceFileName,
    SourceKind SourceKind,
    string? ErrorMessage)
{
    /// <summary>Images cropped from a scanned document; the Markdown links to them by relative path.</summary>
    public ImportedAssets? Assets { get; init; }

    public static DocumentIngestResult Ok(string markdown, string sourceFileName, SourceKind kind) =>
        new(true, markdown, sourceFileName, kind, null);

    public static DocumentIngestResult Fail(SourceKind kind, string errorMessage, string? sourceFileName = null) =>
        new(false, null, sourceFileName, kind, errorMessage);
}
