using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Folio.App.Search;

/// <summary>
/// Shared helpers for keyless scholarly article indexes.
/// </summary>
internal static class ScholarlySearch
{
    /// <summary>Wikimedia and other services ask programs for a contact address. This page is public and names no person.</summary>
    public const string UserAgent = "Folio/1.0 (+https://github.com/vectrus/folio)";

    private static readonly Regex TagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(25) };

    public static HttpClient SharedClient => SharedHttpClient;

    public static string SanitizeQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return string.Empty;
        }

        string cleaned = query.Trim()
            .Replace('*', ' ')
            .Replace('?', ' ')
            .Replace('~', ' ')
            .Replace('/', ' ')
            .Replace('\\', ' ');
        return WhitespaceRegex.Replace(cleaned, " ").Trim();
    }

    public static async Task<string> GetAsync(
        HttpClient http,
        string url,
        string providerName,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SearchHttpRetry.SendAsync(
            http,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                request.Headers.TryAddWithoutValidation(
                    "Accept",
                    "application/json, application/atom+xml, text/xml, */*");
                return request;
            },
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"{providerName} search failed ({(int)response.StatusCode}).");
        }

        return body;
    }

    public static string StripMarkup(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string decoded = WebUtility.HtmlDecode(TagRegex.Replace(text, " "));
        return WhitespaceRegex.Replace(decoded, " ").Trim();
    }

    public static string Truncate(string? text, int maxChars = 400)
    {
        string value = (text ?? string.Empty).Trim();
        if (value.Length <= maxChars)
        {
            return value;
        }

        return value[..maxChars].TrimEnd() + "…";
    }

    public static string JoinSnippet(params string?[] parts)
    {
        var bits = parts
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .ToList();
        return Truncate(string.Join(" · ", bits));
    }

    public static string DoiUrl(string? doi)
    {
        string value = (doi ?? string.Empty).Trim();
        if (value.StartsWith("https://doi.org/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("http://doi.org/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://dx.doi.org/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("http://dx.doi.org/", StringComparison.OrdinalIgnoreCase))
        {
            return "https://doi.org/" + value[(value.IndexOf("doi.org/", StringComparison.OrdinalIgnoreCase) + 8)..].Trim('/');
        }

        if (value.StartsWith("doi:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[4..].Trim();
        }

        return string.IsNullOrWhiteSpace(value) ? string.Empty : "https://doi.org/" + value.Trim('/');
    }

    public static string FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    public static string? ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    public static string ReadFirstArrayString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return string.Empty;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    return item.GetString()!.Trim();
                }
            }
        }

        return string.Empty;
    }

    public static string ReconstructOpenAlexAbstract(JsonElement work)
    {
        if (!work.TryGetProperty("abstract_inverted_index", out JsonElement index) ||
            index.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var positions = new SortedDictionary<int, string>();
        foreach (JsonProperty property in index.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement pos in property.Value.EnumerateArray())
            {
                if (pos.TryGetInt32(out int i) && !positions.ContainsKey(i))
                {
                    positions[i] = property.Name;
                }
            }
        }

        if (positions.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (string word in positions.Values)
        {
            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(word);
        }

        return sb.ToString();
    }
}
