namespace Folio.App.Ai;

public sealed record SummarizeResult(
    string Markdown,
    string SummaryBody,
    string VerificationBody,
    int ModelCallCount,
    int ChunkCount,
    bool UsedChunking);
