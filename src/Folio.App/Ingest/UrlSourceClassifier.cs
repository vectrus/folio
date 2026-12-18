namespace Folio.App.Ingest;

public static class UrlSourceClassifier
{
    private static readonly HashSet<string> UnsupportedVideoHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "vimeo.com",
        "www.vimeo.com",
        "player.vimeo.com",
        "dailymotion.com",
        "www.dailymotion.com",
        "twitch.tv",
        "www.twitch.tv",
        "clips.twitch.tv",
        "tiktok.com",
        "www.tiktok.com",
        "vm.tiktok.com",
        "fb.watch",
        "streamable.com",
        "www.streamable.com",
        "rumble.com",
        "www.rumble.com",
        "bilibili.com",
        "www.bilibili.com",
    };

    public const string UnsupportedVideoMessage =
        "This video host is not supported in Folio. Only YouTube URLs with accessible captions/transcripts can be imported.";

    public static bool TryCreateUri(string? input, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string raw = input.Trim();
        if (Uri.TryCreate(raw, UriKind.Absolute, out Uri? absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp ||
             absolute.Scheme == Uri.UriSchemeHttps ||
             absolute.Scheme == Uri.UriSchemeFile))
        {
            uri = absolute;
            return true;
        }

        if (Uri.TryCreate("https://" + raw, UriKind.Absolute, out Uri? httpsUri) &&
            httpsUri.Scheme == Uri.UriSchemeHttps)
        {
            uri = httpsUri;
            return true;
        }

        return false;
    }

    public static SourceKind Classify(Uri uri)
    {
        if (YouTubeUrlParser.IsYouTubeHost(uri.Host))
        {
            return SourceKind.YouTube;
        }

        string host = uri.Host.Trim().ToLowerInvariant();
        if (UnsupportedVideoHosts.Contains(host) ||
            host.EndsWith(".vimeo.com", StringComparison.OrdinalIgnoreCase) ||
            LooksLikeFacebookWatch(uri))
        {
            return SourceKind.UnsupportedVideo;
        }

        return SourceKind.Url;
    }

    private static bool LooksLikeFacebookWatch(Uri uri)
    {
        if (!uri.Host.Contains("facebook.", StringComparison.OrdinalIgnoreCase) &&
            !uri.Host.Equals("fb.watch", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return uri.AbsolutePath.Contains("/watch", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("fb.watch", StringComparison.OrdinalIgnoreCase);
    }
}
