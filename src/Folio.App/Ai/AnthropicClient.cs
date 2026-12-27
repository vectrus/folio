using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Folio.App.Ai;

public sealed class AnthropicClient : IAiClient
{
    private static readonly HttpClient SharedHttpClient = AiHttp.Create(TimeSpan.FromMinutes(10));

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly int _maxOutputTokens;
    private readonly int _maxContinuations;
    private AiResolvedRequest? _request;

    public AnthropicClient(
        string apiKey,
        string model,
        int maxOutputTokens = 32_768,
        int maxContinuations = 4,
        HttpClient? httpClient = null,
        AiResolvedRequest? request = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = string.IsNullOrWhiteSpace(model) ? AppSettings.DefaultAnthropicModel : model.Trim();
        _maxOutputTokens = AiModelLimits.ClampOutputTokens(AiProvider.Anthropic, _model, maxOutputTokens);
        _maxContinuations = Math.Clamp(maxContinuations, 0, 20);
        _http = httpClient ?? SharedHttpClient;
        _request = request;
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        _ = await ListModelsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var ids = new List<string>();
        string? afterId = null;

        for (int page = 0; page < 20; page++)
        {
            string url = "https://api.anthropic.com/v1/models?limit=100";
            if (!string.IsNullOrEmpty(afterId))
            {
                url += "&after_id=" + Uri.EscapeDataString(afterId);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AddHeaders(request);
            using var response = await SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(AiRequestErrors.Describe("Anthropic", response.StatusCode, body));
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("Unexpected Anthropic models response.");
            }

            string? lastId = null;
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idProp))
                {
                    string? id = idProp.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ids.Add(id);
                        lastId = id;
                    }
                }
            }

            bool hasMore = doc.RootElement.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True;
            if (!hasMore || string.IsNullOrEmpty(lastId))
            {
                break;
            }

            afterId = lastId;
        }

        ids.Sort(StringComparer.OrdinalIgnoreCase);
        return ids;
    }

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        string prompt = userPrompt;
        bool truncated;

        for (int attempt = 0; attempt <= _maxContinuations; attempt++)
        {
            (string chunk, truncated) = await CompleteOnceAsync(systemPrompt, prompt, cancellationToken);
            sb.Append(chunk);

            if (truncated && string.IsNullOrWhiteSpace(AiResponseText.VisibleAnswer(sb.ToString())))
            {
                throw new InvalidOperationException(AiResponseText.ThinkingUsedOutputMessage("Anthropic"));
            }

            if (!truncated)
            {
                break;
            }

            if (attempt == _maxContinuations)
            {
                throw new InvalidOperationException(
                    "AI output was truncated at the token limit after the maximum number of continuations. " +
                    "Raise Max output tokens / continuations in Settings, or combine without AI.");
            }

            // Ask the model to continue seamlessly from the cut-off.
            prompt =
                "Continue the Markdown document exactly from where you stopped. " +
                "Do not repeat earlier content. Output only the continuation.\n\n" +
                "--- last characters of what you already wrote ---\n" +
                TakeTail(sb.ToString(), 1500);
        }

        string result = AiResponseText.VisibleAnswer(sb.ToString()).Trim();
        if (string.IsNullOrWhiteSpace(result))
        {
            throw new InvalidOperationException("Anthropic returned an empty response.");
        }

        return StripMarkdownFences(result);
    }

    private async Task<(string Text, bool Truncated)> CompleteOnceAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = _model,
            ["max_tokens"] = _maxOutputTokens,
            ["system"] = systemPrompt,
            ["messages"] = new[]
            {
                new { role = "user", content = userPrompt },
            },
        };
        if (_request?.Temperature is double temperature)
        {
            payload["temperature"] = temperature;
        }

        if (!string.IsNullOrWhiteSpace(_request?.Effort))
        {
            payload["output_config"] = new { effort = _request.Effort };
        }

        string body = await SendWithRetryAsync(payload, cancellationToken);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Unexpected Anthropic response (missing content).");
        }

        var sb = new StringBuilder();
        foreach (var block in content.EnumerateArray())
        {
            if (block.TryGetProperty("type", out var type) &&
                type.GetString() == "text" &&
                block.TryGetProperty("text", out var text))
            {
                sb.Append(text.GetString() ?? string.Empty);
            }
        }

        string stopReason = doc.RootElement.TryGetProperty("stop_reason", out var stop)
            ? stop.GetString() ?? string.Empty
            : string.Empty;
        bool truncated = string.Equals(stopReason, "max_tokens", StringComparison.OrdinalIgnoreCase);

        return (sb.ToString(), truncated);
    }

    private async Task<string> SendWithRetryAsync(Dictionary<string, object?> payload, CancellationToken cancellationToken)
    {
        const int maxAttempts = 4;
        for (int attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            AddHeaders(request);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return body;
            }

            if ((int)response.StatusCode == 400 && TryDropRejectedParameter(payload, body))
            {
                continue;
            }

            bool transient = (int)response.StatusCode == 429 || (int)response.StatusCode >= 500;
            if (!transient || attempt >= maxAttempts)
            {
                throw new InvalidOperationException(AiRequestErrors.Describe("Anthropic", response.StatusCode, body));
            }

            await Task.Delay(GetRetryDelay(response, attempt), cancellationToken);
        }
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests &&
            response.Headers.RetryAfter is { } retryAfter)
        {
            if (retryAfter.Delta is { } delta)
            {
                return delta;
            }

            if (retryAfter.Date is { } date)
            {
                TimeSpan wait = date - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    return wait;
                }
            }
        }

        return TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
    }

    private static string TakeTail(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
        {
            return text;
        }

        return text[^maxChars..];
    }

    private bool TryDropRejectedParameter(Dictionary<string, object?> payload, string body)
    {
        if (payload.ContainsKey("temperature") && body.Contains("temperature", StringComparison.OrdinalIgnoreCase))
        {
            payload.Remove("temperature");
            AiRequestRules.RememberRejected(AiConnectionKind.Anthropic, _model, "temperature");
            return true;
        }

        if (payload.ContainsKey("output_config") &&
            (body.Contains("effort", StringComparison.OrdinalIgnoreCase) ||
             body.Contains("output_config", StringComparison.OrdinalIgnoreCase)))
        {
            payload.Remove("output_config");
            AiRequestRules.RememberRejected(AiConnectionKind.Anthropic, _model, "effort");
            return true;
        }

        return false;
    }

    private void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("x-api-key", _apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException(AiRequestErrors.Unreachable("Anthropic", ex), ex);
        }
    }

    private static string DescribeError(System.Net.HttpStatusCode status, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
            {
                return $"Anthropic ({(int)status}): {message.GetString()}";
            }
        }
        catch
        {
            // Fall through.
        }

        return $"Anthropic request failed ({(int)status}).";
    }

    internal static string StripMarkdownFences(string text)
    {
        string t = text.Trim();
        if (t.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = t.IndexOf('\n');
            if (firstNl > 0)
            {
                t = t[(firstNl + 1)..];
            }

            if (t.EndsWith("```", StringComparison.Ordinal))
            {
                t = t[..^3].TrimEnd();
            }
        }

        return t.Trim();
    }
}
