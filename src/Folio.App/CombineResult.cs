namespace Folio.App;

public sealed record CombineSkippedFile(string Path, string FileName, string Reason);

public sealed record CombineResult(
    bool Success,
    string? Markdown,
    IReadOnlyList<string> IncludedFileNames,
    IReadOnlyList<CombineSkippedFile> Skipped,
    string? ErrorMessage)
{
    public static CombineResult Ok(
        string markdown,
        IReadOnlyList<string> includedFileNames,
        IReadOnlyList<CombineSkippedFile> skipped) =>
        new(true, markdown, includedFileNames, skipped, null);

    public static CombineResult Fail(
        string errorMessage,
        IReadOnlyList<CombineSkippedFile>? skipped = null) =>
        new(false, null, [], skipped ?? [], errorMessage);
}
