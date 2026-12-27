using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Folio.App.Ai;

internal static class AiRequestErrors
{
    public static string Describe(string connectionName, HttpStatusCode status, string body)
    {
        int code = (int)status;
        if (code is >= 300 and < 400)
        {
            return $"{connectionName}: the server redirected the request. Folio did not follow it with the key attached.";
        }

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return $"{connectionName}: key refused ({code}). {Detail(body)}".Trim();
        }

        if (status is HttpStatusCode.NotFound)
        {
            return $"{connectionName}: model unknown ({code}). {Detail(body)}".Trim();
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return $"{connectionName}: limit reached ({code}). {Detail(body)}".Trim();
        }

        string detail = Detail(body);
        return string.IsNullOrWhiteSpace(detail)
            ? $"{connectionName}: unexpected answer ({code})."
            : $"{connectionName}: unexpected answer ({code}): {detail}";
    }

    public static string Unreachable(string connectionName, Exception ex) =>
        $"{connectionName}: address not reachable. {ex.Message}";

    private static string Detail(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString() ?? string.Empty;
                }

                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message))
                {
                    return message.GetString() ?? string.Empty;
                }
            }
        }
        catch
        {
            // Fall through.
        }

        return string.Empty;
    }
}
