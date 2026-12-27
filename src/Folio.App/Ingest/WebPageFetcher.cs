using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Folio.App.Ingest;

public sealed class WebPageFetcher : IWebPageFetcher, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public WebPageFetcher(HttpMessageHandler? handler = null)
    {
        if (handler is null)
        {
            _http = CreateDefaultClient();
            _ownsClient = true;
        }
        else
        {
            _http = new HttpClient(handler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Folio/1.0 (+https://local; research ingest)");
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
            _ownsClient = true;
        }
    }

    public WebPageFetcher(HttpClient httpClient)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _ownsClient = false;
    }

    public async Task<WebPageFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri.Scheme == Uri.UriSchemeFile)
        {
            return await FetchFileAsync(uri, cancellationToken);
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return WebPageFetchResult.Fail($"Unsupported URL scheme \"{uri.Scheme}\".");
        }

        if (PublicNetworkHandler.IsLocalOrPrivate(uri.Host))
        {
            return WebPageFetchResult.Fail(PublicNetworkHandler.Refusal);
        }

        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return WebPageFetchResult.Fail(
                    $"Fetch failed ({(int)response.StatusCode} {response.ReasonPhrase}).");
            }

            string? contentType = response.Content.Headers.ContentType?.MediaType;
            if (!IsTextLike(contentType))
            {
                return WebPageFetchResult.Fail(
                    $"Unsupported content type \"{contentType ?? "unknown"}\". Only HTML or plain text pages can be imported.");
            }

            byte[]? bytes = await ReadLimitedAsync(response.Content, cancellationToken);
            if (bytes is null)
            {
                return WebPageFetchResult.Fail($"This page is larger than {MaxBytes / 1_000_000} MB. Save it and import the file instead.");
            }

            string? charset = response.Content.Headers.ContentType?.CharSet;
            string body = DecodeBody(bytes, charset);
            return WebPageFetchResult.Ok(contentType ?? "text/html", body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return WebPageFetchResult.Fail("The page did not answer in time.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.GetBaseException() is PublicNetworkHandler.BlockedAddressException)
        {
            return WebPageFetchResult.Fail(PublicNetworkHandler.Refusal);
        }
        catch (HttpRequestException)
        {
            return WebPageFetchResult.Fail("Fetch failed or was blocked. The page may require login or be unreachable.");
        }
        catch (Exception ex)
        {
            return WebPageFetchResult.Fail($"Fetch failed:\n{ex.Message}");
        }
    }

    private static async Task<WebPageFetchResult> FetchFileAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            string path = uri.LocalPath;
            if (uri.IsUnc)
            {
                // Opening a share sends the Windows sign-in to that computer.
                return WebPageFetchResult.Fail("Refusing to open a file on another computer by address. Use Import instead.");
            }

            if (!File.Exists(path))
            {
                return WebPageFetchResult.Fail($"File not found:\n{path}");
            }

            string body = await File.ReadAllTextAsync(path, cancellationToken);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string contentType = ext is ".txt" or ".md" or ".markdown" ? "text/plain" : "text/html";
            return WebPageFetchResult.Ok(contentType, body);
        }
        catch (Exception ex)
        {
            return WebPageFetchResult.Fail($"Could not read local file:\n{ex.Message}");
        }
    }

    private const int MaxBytes = 20_000_000;

    /// <summary>Null when the page is larger than <see cref="MaxBytes"/>, also when the server does not say so first.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxBytes)
        {
            return null;
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        byte[] block = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(block, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                return null;
            }

            buffer.Write(block, 0, read);
        }

        return buffer.ToArray();
    }

    private static bool IsTextLike(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            // Some servers omit Content-Type; still try as HTML.
            return true;
        }

        contentType = contentType.Trim().ToLowerInvariant();
        return contentType.StartsWith("text/", StringComparison.Ordinal)
               || contentType.Contains("html", StringComparison.Ordinal)
               || contentType is "application/xhtml+xml" or "application/xml" or "application/rss+xml" or "application/atom+xml";
    }

    private static string DecodeBody(byte[] bytes, string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim().Trim('"')).GetString(bytes);
            }
            catch
            {
                // Fall through to UTF-8 / 1252.
            }
        }

        return MarkdownFileReader.DecodeText(bytes);
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient(PublicNetworkHandler.Create())
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Folio/1.0 (+https://local; research ingest)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        return client;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
