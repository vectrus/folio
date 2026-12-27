using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Folio.App.Ai;

public sealed class OpenAiClient : IAiClient
{
    private static readonly HttpClient SharedHttpClient = AiHttp.Create(TimeSpan.FromMinutes(10));

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly int _maxOutputTokens;
    private readonly int _maxContinuations;
    private readonly string _modelsUrl;
    private readonly string _chatCompletionsUrl;
    private readonly string _connectionName;
    private readonly bool _filterOpenAiModelIds;
    private readonly AiKeyHeaderStyle _keyHeaderStyle;
    private readonly AiConnectionKind _connectionKind;
    private AiResolvedRequest? _request;

    public OpenAiClient(
        string apiKey,
        string model,
        int maxOutputTokens = 32_768,
        int maxContinuations = 4,
        HttpClient? httpClient = null,
        string? baseAddress = null,
        string? connectionName = null,
        AiConnectionKind connectionKind = AiConnectionKind.OpenAi,
        AiKeyHeaderStyle keyHeaderStyle = AiKeyHeaderStyle.Bearer,
        AiResolvedRequest? request = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = string.IsNullOrWhiteSpace(model) ? AppSettings.DefaultOpenAiModel : model.Trim();
        _maxOutputTokens = AiModelLimits.ClampOutputTokens(connectionKind, _model, maxOutputTokens);
        _maxContinuations = Math.Clamp(maxContinuations, 0, 20);
        _http = httpClient ?? SharedHttpClient;
        string root = NormalizeBaseAddress(baseAddress);
        _modelsUrl = root + "/models";
        _chatCompletionsUrl = root + "/chat/completions";
        _connectionName = string.IsNullOrWhiteSpace(connectionName) ? "OpenAI" : connectionName.Trim();
        _filterOpenAiModelIds = connectionKind == AiConnectionKind.OpenAi;
        _keyHeaderStyle = keyHeaderStyle;
        _connectionKind = connectionKind;
        _request = request;
    }

    internal static string NormalizeBaseAddress(string? baseAddress)
    {
        string root = string.IsNullOrWhiteSpace(baseAddress)
            ? "https://api.openai.com/v1"
            : baseAddress.Trim();
        if (root.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            root = root[..^"/chat/completions".Length];
        }

        return root.TrimEnd('/');
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        _ = await ListModelsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _modelsUrl);
        ApplyKey(request);
        using var response = await SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(AiRequestErrors.Describe(_connectionName, response.StatusCode, body));
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"{_connectionName}: unexpected answer (model list).");
        }

        var ids = new List<string>();
        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idProp))
            {
                continue;
            }

            string? id = idProp.GetString();
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (_connectionKind == AiConnectionKind.Gemini &&
                id.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            {
                id = id["models/".Length..];
            }

            if (!_filterOpenAiModelIds ||
                id.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("o1", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("o3", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("o4", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("chatgpt-", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(id);
            }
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
                throw new InvalidOperationException(AiResponseText.ThinkingUsedOutputMessage(_connectionName));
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

            prompt =
                "Continue the Markdown document exactly from where you stopped. " +
                "Do not repeat earlier content. Output only the continuation.\n\n" +
                "--- last characters of what you already wrote ---\n" +
                TakeTail(sb.ToString(), 1500);
        }

        string result = AiResponseText.VisibleAnswer(sb.ToString()).Trim();
        if (string.IsNullOrWhiteSpace(result))
        {
            throw new InvalidOperationException($"{_connectionName} returned an empty response.");
        }

        return AnthropicClient.StripMarkdownFences(result);
    }

    private async Task<(string Text, bool Truncated)> CompleteOnceAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        // Prefer max_completion_tokens for newer models; fall back field name if rejected.
        var payload = new Dictionary<string, object?>
        {
            ["model"] = _model,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
            ["max_completion_tokens"] = _maxOutputTokens,
        };

        ApplySampling(payload);

        string body = await SendChatCompletionAsync(payload, cancellationToken);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"{_connectionName}: unexpected answer (missing choices).");
        }

        var choice = choices[0];
        string? text = null;
        if (choice.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content) &&
            content.ValueKind is JsonValueKind.String)
        {
            text = content.GetString();
        }

        string finish = choice.TryGetProperty("finish_reason", out var fr)
            ? fr.GetString() ?? string.Empty
            : string.Empty;
        bool truncated = string.Equals(finish, "length", StringComparison.OrdinalIgnoreCase);

        return (AiResponseText.VisibleAnswer(text), truncated);
    }

    private async Task<string> SendChatCompletionAsync(Dictionary<string, object?> payload, CancellationToken cancellationToken)
    {
        const int maxAttempts = 4;
        bool triedMaxTokensFallback = false;
        for (int attempt = 1; ; )
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _chatCompletionsUrl);
            ApplyKey(request);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return body;
            }

            // Retry once with classic max_tokens if the API rejects max_completion_tokens.
            if (!triedMaxTokensFallback && (int)response.StatusCode == 400 &&
                body.Contains("max_completion_tokens", StringComparison.OrdinalIgnoreCase))
            {
                triedMaxTokensFallback = true;
                payload.Remove("max_completion_tokens");
                payload["max_tokens"] = _maxOutputTokens;
                continue;
            }

            if ((int)response.StatusCode == 400 && TryDropRejectedParameter(payload, body))
            {
                continue;
            }

            bool transient = (int)response.StatusCode == 429 || (int)response.StatusCode >= 500;
            if (!transient || attempt >= maxAttempts)
            {
                throw new InvalidOperationException(AiRequestErrors.Describe(_connectionName, response.StatusCode, body));

            }

            await Task.Delay(GetRetryDelay(response, attempt), cancellationToken);
            attempt++;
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

    private void ApplySampling(Dictionary<string, object?> payload)
    {
        if (_request is null)
        {
            if (!_model.StartsWith("o1", StringComparison.OrdinalIgnoreCase) &&
                !_model.StartsWith("o3", StringComparison.OrdinalIgnoreCase) &&
                !_model.StartsWith("o4", StringComparison.OrdinalIgnoreCase) &&
                !_model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase))
            {
                payload["temperature"] = 0.2;
            }

            return;
        }

        if (_request.Temperature is double temperature)
        {
            payload["temperature"] = temperature;
        }

        if (!string.IsNullOrWhiteSpace(_request.Effort))
        {
            payload["reasoning_effort"] = _request.Effort;
        }
    }

    private bool TryDropRejectedParameter(Dictionary<string, object?> payload, string body)
    {
        foreach (string parameter in new[] { "temperature", "reasoning_effort" })
        {
            if (payload.ContainsKey(parameter) &&
                body.Contains(parameter, StringComparison.OrdinalIgnoreCase))
            {
                payload.Remove(parameter);
                AiRequestRules.RememberRejected(_connectionKind, _model, parameter == "reasoning_effort" ? "effort" : parameter);
                if (_request is not null)
                {
                    _request = parameter == "temperature"
                        ? _request with { Temperature = null, TemperatureNote = "temperature not supported" }
                        : _request with { Effort = null, EffortNote = "effort not supported" };
                }

                return true;
            }
        }

        return false;
    }

    private void ApplyKey(HttpRequestMessage request)
    {
        if (_keyHeaderStyle == AiKeyHeaderStyle.None ||
            string.IsNullOrWhiteSpace(_apiKey) ||
            string.Equals(_apiKey, "none", StringComparison.Ordinal))
        {
            return;
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException(AiRequestErrors.Unreachable(_connectionName, ex), ex);
        }
    }
}
