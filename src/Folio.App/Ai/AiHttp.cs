using System.Net.Http;

namespace Folio.App.Ai;

internal static class AiHttp
{
    public static HttpClient Create(TimeSpan timeout) =>
        new(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true)
        {
            Timeout = timeout,
        };
}
