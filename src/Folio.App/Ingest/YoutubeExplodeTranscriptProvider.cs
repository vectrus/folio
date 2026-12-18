using System.Text;
using YoutubeExplode;
using YoutubeExplode.Exceptions;

namespace Folio.App.Ingest;

public sealed class YoutubeExplodeTranscriptProvider : IYoutubeTranscriptProvider
{
    private readonly YoutubeClient _client;

    public YoutubeExplodeTranscriptProvider(YoutubeClient? client = null)
    {
        _client = client ?? new YoutubeClient();
    }

    public async Task<YoutubeTranscriptResult> TryGetTranscriptAsync(
        string videoId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(videoId))
        {
            return YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage);
        }

        try
        {
            var video = await _client.Videos.GetAsync(videoId, cancellationToken);
            string title = string.IsNullOrWhiteSpace(video.Title) ? videoId : video.Title;

            var manifest = await _client.Videos.ClosedCaptions.GetManifestAsync(videoId, cancellationToken);
            var tracks = manifest.Tracks;
            if (tracks.Count == 0)
            {
                return YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage);
            }

            // Prefer English, otherwise first available track.
            var track = tracks.FirstOrDefault(t =>
                           t.Language.Code.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                       ?? tracks[0];

            var captions = await _client.Videos.ClosedCaptions.GetAsync(track, cancellationToken);
            var builder = new StringBuilder();
            foreach (var caption in captions.Captions)
            {
                string line = (caption.Text ?? string.Empty).Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }

                builder.Append(line);
            }

            string transcript = builder.ToString().Trim();
            if (PdfTextExtractor.CountNonWhitespace(transcript) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars)
            {
                return YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage);
            }

            return YoutubeTranscriptResult.Ok(title, transcript);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (VideoUnavailableException)
        {
            return YoutubeTranscriptResult.Fail("This YouTube video is unavailable.");
        }
        catch (Exception)
        {
            // Do not log request details that might include tokens; keep user-facing message generic.
            return YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage);
        }
    }
}
