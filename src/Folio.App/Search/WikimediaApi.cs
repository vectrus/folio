using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Folio.App.Ingest;

namespace Folio.App.Search;

/// <summary>
/// One polite route to the wikis of Wikimedia: one request at a time, with a wait when a wiki says that it is busy.
/// See https://www.mediawiki.org/wiki/API:Etiquette.
/// </summary>
internal static class WikimediaApi
{
    private const int Attempts = 3;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(20);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly HttpClient Shared = new(PublicNetworkHandler.Create())
    {
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 40_000_000,
    };

    /// <param name="wiki">For people, such as "Wikisource". The address follows from it.</param>
    /// <param name="parameters">Names and values. This method escapes the values.</param>
    public static async Task<JsonDocument> GetAsync(
        HttpClient? http, string wiki, string language, CancellationToken cancellation, params (string Name, string Value)[] parameters)
    {
        string url = $"https://{language}.{wiki.ToLowerInvariant()}.org/w/api.php?format=json&formatversion=2&maxlag=5" +
            string.Concat(parameters.Select(p => $"&{p.Name}={Uri.EscapeDataString(p.Value)}"));
        await OneAtATime.WaitAsync(cancellation);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", ScholarlySearch.UserAgent);
                using HttpResponseMessage response = await (http ?? Shared).SendAsync(request, cancellation);
                string body = await response.Content.ReadAsStringAsync(cancellation);
                int status = (int)response.StatusCode;
                bool busy = status is 429 or >= 500;
                if (!busy)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException($"{wiki} refused the question ({status}).");
                    }

                    JsonDocument document = JsonDocument.Parse(body);
                    // A busy wiki answers with status 200 and an error in the text.
                    string code = document.RootElement.TryGetProperty("error", out JsonElement error)
                        ? ScholarlySearch.ReadString(error, "code") ?? "unknown" : string.Empty;
                    if (code is "" or "missingtitle")
                    {
                        return document;
                    }

                    document.Dispose();
                    busy = code is "maxlag" or "ratelimited" or "readonly" || code.Contains("too-busy", StringComparison.Ordinal);
                    if (!busy)
                    {
                        throw new InvalidOperationException($"{wiki} could not answer the question ({code}).");
                    }
                }

                TimeSpan wait = response.Headers.RetryAfter is { } after
                    ? after.Delta ?? (after.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero
                    : TimeSpan.FromSeconds(attempt * 2);
                if (attempt == Attempts || wait > LongestWait)
                {
                    throw new InvalidOperationException($"{wiki} is busy now. Try again in a few minutes.");
                }

                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, cancellation);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Folio could not reach {wiki}. Check the internet connection, or try again later.", ex);
        }
        catch (OperationCanceledException ex) when (!cancellation.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{wiki} did not answer in time. Try again later.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{wiki} gave an answer that Folio cannot read.", ex);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    public static async Task<IReadOnlyList<WebSearchHit>> SearchAsync(
        HttpClient? http, string wiki, string language, string words, int count, CancellationToken cancellation)
    {
        using JsonDocument answer = await GetAsync(
            http, wiki, language, cancellation,
            ("action", "query"), ("list", "search"), ("srnamespace", "0"), ("srprop", "snippet"),
            ("srlimit", Math.Clamp(count, 1, 20).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("srsearch", words));
        return Hits(answer.RootElement, wiki, language);
    }

    public static IReadOnlyList<WebSearchHit> Hits(JsonElement answer, string wiki, string language)
    {
        if (!answer.TryGetProperty("query", out JsonElement query) ||
            !query.TryGetProperty("search", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return results.EnumerateArray()
            .Select(item => (
                Title: ScholarlySearch.ReadString(item, "title")?.Trim() ?? string.Empty,
                Snippet: ScholarlySearch.ReadString(item, "snippet") ?? string.Empty))
            .Where(item => item.Title.Length > 0)
            .Select(item => new WebSearchHit(
                item.Title,
                PageAddress(wiki, language, item.Title),
                System.Net.WebUtility.HtmlDecode(Regex.Replace(item.Snippet, "<[^>]+>", string.Empty)).Trim(),
                wiki))
            .ToList();
    }

    public static string PageAddress(string wiki, string language, string title) =>
        $"https://{language}.{wiki.ToLowerInvariant()}.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_')).Replace("%2F", "/", StringComparison.Ordinal);

    /// <summary>Asks each language in turn. One that fails counts only when no other answered.</summary>
    public static async Task<IReadOnlyList<WebSearchHit>> InTurnAsync(
        IReadOnlyList<string> languages, int count, CancellationToken cancellation, Func<string, Task<IReadOnlyList<WebSearchHit>>> search)
    {
        var batches = new List<IReadOnlyList<WebSearchHit>>();
        Exception? problem = null;
        foreach (string language in languages)
        {
            try
            {
                batches.Add(await search(language));
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested)
            {
                CrashLog.Write("WikimediaApi.InTurnAsync " + language, ex);
                problem = ex;
            }
        }

        return batches.Count == 0 && problem is not null
            ? throw new InvalidOperationException(problem.Message, problem)
            : ArticleSearch.Interleave(batches, count);
    }
}
