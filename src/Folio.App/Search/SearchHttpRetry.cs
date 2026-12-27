using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Folio.App.Search;

internal static class SearchHttpRetry
{
    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(1500),
    };

    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(20);

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient http,
        Func<HttpRequestMessage> createRequest,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage? response = null;
        for (int attempt = 0; ; attempt++)
        {
            response?.Dispose();
            using HttpRequestMessage request = createRequest();
            response = await http.SendAsync(request, cancellationToken);

            bool isTransient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!isTransient || attempt >= RetryDelays.Length)
            {
                return response;
            }

            TimeSpan delay = GetRetryAfterDelay(response) ?? RetryDelays[attempt];
            if (delay > MaxRetryWait)
            {
                // Waiting minutes for one search service would look like a hang.
                return response;
            }

            await Task.Delay(delay, cancellationToken);
        }
    }

    private static TimeSpan? GetRetryAfterDelay(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        RetryConditionHeaderValue? retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta.HasValue)
        {
            return retryAfter.Delta.Value;
        }

        if (retryAfter.Date.HasValue)
        {
            TimeSpan delta = retryAfter.Date.Value - DateTimeOffset.UtcNow;
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        return null;
    }
}
