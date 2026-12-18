using System.Text;

namespace Folio.App.Ingest;

/// <summary>
/// Gates and ingests http(s)/file HTML pages and YouTube caption transcripts.
/// </summary>
public static class UrlIngestService
{
    public const int MinimumUsableNonWhitespaceChars = DocumentCapabilityGate.MinimumPdfNonWhitespaceChars;

    public static async Task<CapabilityCheckResult> CheckAsync(
        string url,
        IYoutubeTranscriptProvider? youtube = null,
        IWebPageFetcher? web = null,
        CancellationToken cancellationToken = default)
    {
        DocumentIngestResult probe = await IngestAsync(
            url,
            youtube,
            web,
            maxCharacters: null,
            cancellationToken);

        if (probe.Success)
        {
            return CapabilityCheckResult.Ok(probe.SourceKind);
        }

        return CapabilityCheckResult.Fail(
            probe.SourceKind,
            probe.ErrorMessage ?? "This URL cannot be imported.");
    }

    public static async Task<DocumentIngestResult> IngestAsync(
        string url,
        IYoutubeTranscriptProvider? youtube = null,
        IWebPageFetcher? web = null,
        int? maxCharacters = null,
        CancellationToken cancellationToken = default)
    {
        if (!UrlSourceClassifier.TryCreateUri(url, out Uri uri))
        {
            return DocumentIngestResult.Fail(
                SourceKind.Unsupported,
                "Enter a valid http(s) URL (or a local file:// HTML path).");
        }

        SourceKind kind = UrlSourceClassifier.Classify(uri);
        int maxChars = maxCharacters ?? AppSettings.Load().ClampMaxInputCharacters();

        return kind switch
        {
            SourceKind.UnsupportedVideo => DocumentIngestResult.Fail(
                SourceKind.UnsupportedVideo,
                UrlSourceClassifier.UnsupportedVideoMessage,
                uri.Host),
            SourceKind.YouTube => await IngestYouTubeAsync(uri, youtube, maxChars, cancellationToken),
            SourceKind.Url => await IngestWebPageAsync(uri, web, maxChars, cancellationToken),
            _ => DocumentIngestResult.Fail(SourceKind.Unsupported, "Unsupported URL.", uri.Host),
        };
    }

    private static async Task<DocumentIngestResult> IngestYouTubeAsync(
        Uri uri,
        IYoutubeTranscriptProvider? youtube,
        int maxChars,
        CancellationToken cancellationToken)
    {
        if (!YouTubeUrlParser.TryParseVideoId(uri.ToString(), out string videoId))
        {
            return DocumentIngestResult.Fail(
                SourceKind.YouTube,
                "Could not parse a YouTube video id from this URL.",
                "YouTube");
        }

        IYoutubeTranscriptProvider provider = youtube ?? new YoutubeExplodeTranscriptProvider();
        YoutubeTranscriptResult transcript = await provider.TryGetTranscriptAsync(videoId, cancellationToken);
        if (!transcript.Success || string.IsNullOrWhiteSpace(transcript.Transcript))
        {
            return DocumentIngestResult.Fail(
                SourceKind.YouTube,
                transcript.ErrorMessage ?? YouTubeUrlParser.NoCaptionsMessage,
                transcript.Title ?? videoId);
        }

        string title = string.IsNullOrWhiteSpace(transcript.Title) ? $"YouTube {videoId}" : transcript.Title!;
        string body = Truncate(transcript.Transcript!, maxChars);
        string markdown = BuildProvenanceMarkdown(title, CanonicalYouTubeUrl(videoId), body);
        return DocumentIngestResult.Ok(markdown, title, SourceKind.YouTube);
    }

    private static async Task<DocumentIngestResult> IngestWebPageAsync(
        Uri uri,
        IWebPageFetcher? web,
        int maxChars,
        CancellationToken cancellationToken)
    {
        using var owned = web is null ? new WebPageFetcher() : null;
        IWebPageFetcher fetcher = web ?? owned!;

        WebPageFetchResult fetch = await fetcher.FetchAsync(uri, cancellationToken);
        if (!fetch.Success || fetch.Body is null)
        {
            return DocumentIngestResult.Fail(
                SourceKind.Url,
                fetch.ErrorMessage ?? "Fetch failed.",
                uri.Host);
        }

        string contentType = fetch.ContentType ?? string.Empty;
        string? title;
        string text;

        if (contentType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase) ||
            contentType.StartsWith("text/markdown", StringComparison.OrdinalIgnoreCase))
        {
            title = uri.Segments.LastOrDefault()?.Trim('/') is { Length: > 0 } name ? name : uri.Host;
            text = fetch.Body.Trim();
        }
        else
        {
            (title, text) = HtmlMainTextExtractor.Extract(fetch.Body);
            title ??= uri.Host;
        }

        if (PdfTextExtractor.CountNonWhitespace(text) < MinimumUsableNonWhitespaceChars)
        {
            return DocumentIngestResult.Fail(
                SourceKind.Url,
                "This page has no usable extractable text (empty, blocked, or not HTML/text).",
                title);
        }

        string markdown = BuildProvenanceMarkdown(title!, uri.ToString(), Truncate(text, maxChars));
        return DocumentIngestResult.Ok(markdown, title!, SourceKind.Url);
    }

    public static string BuildProvenanceMarkdown(string title, string sourceUrl, string body)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(title.Trim()).AppendLine().AppendLine();
        sb.Append("Source: ").Append(sourceUrl.Trim()).AppendLine().AppendLine();
        sb.Append("---").AppendLine().AppendLine();
        sb.Append(body.TrimEnd()).AppendLine();
        return sb.ToString();
    }

    private static string CanonicalYouTubeUrl(string videoId) =>
        "https://www.youtube.com/watch?v=" + videoId;

    private static string Truncate(string text, int maxChars)
    {
        if (maxChars <= 0 || text.Length <= maxChars)
        {
            return text;
        }

        return text[..maxChars].TrimEnd() + "\n\n…[truncated to Max input characters]";
    }
}
