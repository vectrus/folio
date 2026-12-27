using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Ai;

/// <summary>
/// URL provenance for prior-art notes: cite only sources that were actually provided.
/// </summary>
public static class ResearchProvenance
{
    private static readonly Regex UrlRegex = new(
        @"https?://[^\s\)\]>'""]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<string> ExtractUrls(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        var urls = new List<string>();
        foreach (Match match in UrlRegex.Matches(text))
        {
            string url = TrimUrl(match.Value);
            if (url.Length > 0 && !urls.Contains(url, StringComparer.OrdinalIgnoreCase))
            {
                urls.Add(url);
            }
        }

        return urls;
    }

    public static HashSet<string> CollectAllowedUrls(params string?[] sources)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? source in sources)
        {
            foreach (string url in ExtractUrls(source))
            {
                allowed.Add(url);
            }
        }

        return allowed;
    }

    public static IReadOnlyList<string> FindUnlistedUrls(string? text, ISet<string> allowed)
    {
        var unlisted = new List<string>();
        foreach (string url in ExtractUrls(text))
        {
            if (!allowed.Contains(url) && !allowed.Contains(OtherSlashForm(url)))
            {
                unlisted.Add(url);
            }
        }

        return unlisted;
    }

    public static string RedactUnlistedUrls(string? text, ISet<string> allowed, out IReadOnlyList<string> unlisted)
    {
        unlisted = FindUnlistedUrls(text, allowed);
        if (string.IsNullOrEmpty(text) || unlisted.Count == 0)
        {
            return text ?? string.Empty;
        }

        string result = text;
        foreach (string url in unlisted)
        {
            result = ReplaceIgnoreCase(result, url, "[unlisted URL omitted]");
        }

        return result;
    }

    /// <summary>
    /// Names the addresses that no provided source contains. A model may know a real page, so the text
    /// stays as it is, but the reader sees which links nobody has checked.
    /// </summary>
    public static void AppendUnlistedNotice(StringBuilder sb, IEnumerable<string> unlisted)
    {
        var urls = unlisted.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (urls.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Links to check");
        sb.AppendLine();
        sb.AppendLine("A model wrote these addresses. They were in none of the sources that Folio provided, so they may not exist:");
        sb.AppendLine();
        foreach (string url in urls)
        {
            sb.AppendLine($"- `{url}`");
        }

        sb.AppendLine();
    }

    private static string OtherSlashForm(string url) =>
        url.EndsWith('/') ? url[..^1] : url + "/";

    private static string TrimUrl(string value)
    {
        string url = value.Trim();
        while (url.Length > 0 && ".,;:*_`|".Contains(url[^1]))
        {
            url = url[..^1];
        }

        return url;
    }

    private static string ReplaceIgnoreCase(string text, string oldValue, string newValue)
    {
        int index = 0;
        while (index < text.Length)
        {
            int found = text.IndexOf(oldValue, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return text;
            }

            text = text[..found] + newValue + text[(found + oldValue.Length)..];
            index = found + newValue.Length;
        }

        return text;
    }
}
