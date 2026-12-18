using System.Text.RegularExpressions;

namespace Folio.App.Ingest;

/// <summary>
/// Parses YouTube watch / short / embed / youtu.be URLs into video ids.
/// </summary>
public static partial class YouTubeUrlParser
{
    public const string NoCaptionsMessage =
        "This YouTube URL has no accessible captions/transcript; cannot research it.";

    public static bool IsYouTubeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        host = host.Trim().ToLowerInvariant();
        return host is "youtu.be"
            or "youtube.com"
            or "www.youtube.com"
            or "m.youtube.com"
            or "music.youtube.com"
            or "www.youtube-nocookie.com"
            or "youtube-nocookie.com";
    }

    public static bool TryParseVideoId(string? urlOrId, out string videoId)
    {
        videoId = string.Empty;
        if (string.IsNullOrWhiteSpace(urlOrId))
        {
            return false;
        }

        string raw = urlOrId.Trim();

        if (BareIdRegex().IsMatch(raw))
        {
            videoId = raw;
            return true;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri) &&
            !Uri.TryCreate("https://" + raw, UriKind.Absolute, out uri))
        {
            return false;
        }

        if (!IsYouTubeHost(uri.Host))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();

        if (host is "youtu.be")
        {
            string id = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? string.Empty;
            if (BareIdRegex().IsMatch(id))
            {
                videoId = id;
                return true;
            }

            return false;
        }

        string? v = GetQueryValue(uri.Query, "v");
        if (!string.IsNullOrWhiteSpace(v) && BareIdRegex().IsMatch(v))
        {
            videoId = v;
            return true;
        }

        Match pathMatch = PathIdRegex().Match(uri.AbsolutePath);
        if (pathMatch.Success)
        {
            videoId = pathMatch.Groups[1].Value;
            return true;
        }

        return false;
    }

    private static string? GetQueryValue(string query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        string trimmed = query.TrimStart('?');
        foreach (string part in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string name = eq < 0 ? part : part[..eq];
            if (!string.Equals(Uri.UnescapeDataString(name), key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return eq < 0 ? string.Empty : Uri.UnescapeDataString(part[(eq + 1)..]);
        }

        return null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex BareIdRegex();

    [GeneratedRegex(@"^/(?:shorts|embed|live|v)/([A-Za-z0-9_-]{11})(?:/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathIdRegex();
}
