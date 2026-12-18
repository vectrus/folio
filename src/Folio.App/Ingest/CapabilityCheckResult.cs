namespace Folio.App.Ingest;

public sealed record CapabilityCheckResult(
    bool Capable,
    SourceKind SourceKind,
    string Message)
{
    public static CapabilityCheckResult Ok(SourceKind kind, string? message = null) =>
        new(true, kind, message ?? string.Empty);

    public static CapabilityCheckResult Fail(SourceKind kind, string message) =>
        new(false, kind, message);
}
