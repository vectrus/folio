namespace Folio.App.Ingest;

public sealed record YoutubeTranscriptResult(
    bool Success,
    string? Title,
    string? Transcript,
    string? ErrorMessage)
{
    public static YoutubeTranscriptResult Ok(string title, string transcript) =>
        new(true, title, transcript, null);

    public static YoutubeTranscriptResult Fail(string message) =>
        new(false, null, null, message);
}

/// <summary>
/// Fetches YouTube closed captions / transcript text. Injectable for unit tests.
/// </summary>
public interface IYoutubeTranscriptProvider
{
    Task<YoutubeTranscriptResult> TryGetTranscriptAsync(
        string videoId,
        CancellationToken cancellationToken = default);
}
