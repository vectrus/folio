using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Folio.App.Ai;

public sealed class OllamaClient : IAiClient
{
    private readonly HttpClient _http;
    private readonly string _baseAddress;
    private readonly string _model;
    private readonly int _maxOutputTokens;
    private readonly int _maxContinuations;
    private readonly int _numCtx;
    private readonly string _connectionName;
    private readonly AiResolvedRequest? _request;

    public OllamaClient(
        string baseAddress,
        string model,
        int maxOutputTokens = 32_768,
        int maxContinuations = 4,
        int numCtx = 16_384,
        HttpClient? httpClient = null,
        string? connectionName = null,
        AiResolvedRequest? request = null)
    {
        _baseAddress = string.IsNullOrWhiteSpace(baseAddress) ? "http://localhost:11434" : baseAddress.Trim().TrimEnd('/');
        _model = string.IsNullOrWhiteSpace(model) ? "qwen2.5:7b-instruct" : model.Trim();
        _maxOutputTokens = Math.Max(1, maxOutputTokens);
        _maxContinuations = Math.Clamp(maxContinuations, 0, 20);
        _numCtx = Math.Max(512, numCtx);
        _connectionName = string.IsNullOrWhiteSpace(connectionName) ? "Ollama" : connectionName.Trim();
        _http = httpClient ?? AiHttp.Create(TimeSpan.FromMinutes(30));
        _request = request;
    }

    public int NumCtx => _numCtx;

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        _ = await ListModelsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<OllamaModelInfo> models = await ListModelInfoAsync(cancellationToken);
        return models.Select(m => m.Name).ToList();
    }

    public async Task<IReadOnlyList<OllamaModelInfo>> ListModelInfoAsync(CancellationToken cancellationToken = default)
    {
        string body = await GetAsync("/api/tags", cancellationToken);
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"{_connectionName}: unexpected answer (model list).");
        }

        var result = new List<OllamaModelInfo>();
        foreach (var item in models.EnumerateArray())
        {
            string? name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            OllamaModelInfo info = await ShowAsync(name, cancellationToken);
            if (!info.HasCompletion)
            {
                continue;
            }

            result.Add(info);
        }

        return result;
    }

    public async Task<OllamaModelInfo> ShowAsync(string model, CancellationToken cancellationToken = default)
    {
        string payload = JsonSerializer.Serialize(new { name = model });
        string body = await PostAsync("/api/show", payload, cancellationToken);
        using var doc = JsonDocument.Parse(body);
        var caps = new List<string>();
        if (doc.RootElement.TryGetProperty("capabilities", out var capabilities) &&
            capabilities.ValueKind == JsonValueKind.Array)
        {
            foreach (var cap in capabilities.EnumerateArray())
            {
                string? value = cap.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    caps.Add(value);
                }
            }
        }

        int maxCtx = 0;
        if (doc.RootElement.TryGetProperty("model_info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in info.EnumerateObject())
            {
                if (property.Name.EndsWith(".context_length", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.TryGetInt32(out int ctx))
                {
                    maxCtx = Math.Max(maxCtx, ctx);
                }
            }
        }

        long size = 0;
        if (doc.RootElement.TryGetProperty("size", out var sizeProp))
        {
            sizeProp.TryGetInt64(out size);
        }

        bool cloud = model.Contains("cloud", StringComparison.OrdinalIgnoreCase) ||
                     caps.Any(c => c.Contains("cloud", StringComparison.OrdinalIgnoreCase));
        bool completion = caps.Count == 0 ||
                          caps.Any(c => string.Equals(c, "completion", StringComparison.OrdinalIgnoreCase));

        return new OllamaModelInfo(model, size, maxCtx, completion, cloud);
    }

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        string prompt = userPrompt;
        for (int attempt = 0; attempt <= _maxContinuations; attempt++)
        {
            (string chunk, bool truncated) = await CompleteOnceAsync(systemPrompt, prompt, cancellationToken);
            sb.Append(chunk);

            if (truncated && string.IsNullOrWhiteSpace(sb.ToString()))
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
        var payload = new Dictionary<string, object?>
        {
            ["model"] = _model,
            ["stream"] = false,
            ["truncate"] = false,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
            ["options"] = new Dictionary<string, object?>
            {
                ["num_ctx"] = _numCtx,
                ["num_predict"] = _maxOutputTokens,
            },
        };
        if (_request?.Temperature is double temperature)
        {
            ((Dictionary<string, object?>)payload["options"]!)["temperature"] = temperature;
        }

        if (!string.IsNullOrWhiteSpace(_request?.Effort))
        {
            payload["think"] = _request.Effort is "low" or "medium" or "high"
                ? _request.Effort
                : true;
        }

        string body = await PostAsync("/api/chat", JsonSerializer.Serialize(payload), cancellationToken);
        using var doc = JsonDocument.Parse(body);
        string? text = null;
        if (doc.RootElement.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.String)
        {
            text = content.GetString();
        }

        string? thinking = null;
        if (doc.RootElement.TryGetProperty("message", out var message2) &&
            message2.TryGetProperty("thinking", out var thinkingProp) &&
            thinkingProp.ValueKind == JsonValueKind.String)
        {
            thinking = thinkingProp.GetString();
        }

        _ = thinking;
        bool truncated = false;
        if (doc.RootElement.TryGetProperty("done_reason", out var reason))
        {
            truncated = string.Equals(reason.GetString(), "length", StringComparison.OrdinalIgnoreCase);
        }

        return (AiResponseText.VisibleAnswer(text), truncated);
    }

    private async Task<string> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _baseAddress + path);
        return await SendAsync(request, cancellationToken);
    }

    private async Task<string> PostAsync(string path, string json, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _baseAddress + path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        return await SendAsync(request, cancellationToken);
    }

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException(
                $"{_connectionName} is not running. Start Ollama, then try again. Folio does not start Ollama for you.",
                ex);
        }

        using (response)
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return body;
            }

            string lower = body.ToLowerInvariant();
            if (lower.Contains("not found") || lower.Contains("pull"))
            {
                throw new InvalidOperationException(
                    $"{_connectionName}: model not pulled. Run: ollama pull {_model}");
            }

            if (lower.Contains("context") || lower.Contains("too long") || lower.Contains("exceed"))
            {
                throw new InvalidOperationException($"{_connectionName}: text too long. {body}");
            }

            throw new InvalidOperationException(AiRequestErrors.Describe(_connectionName, response.StatusCode, body));
        }
    }

    private static string TakeTail(string text, int maxChars) =>
        string.IsNullOrEmpty(text) || text.Length <= maxChars ? text : text[^maxChars..];
}

public sealed record OllamaModelInfo(
    string Name,
    long SizeBytes,
    int MaxContextTokens,
    bool HasCompletion,
    bool IsCloud)
{
    public string DisplayName
    {
        get
        {
            string size = SizeBytes > 0 ? $" · {SizeBytes / (1024d * 1024d):0.#} MB" : string.Empty;
            string ctx = MaxContextTokens > 0 ? $" · ctx {MaxContextTokens}" : string.Empty;
            string cloud = IsCloud ? " · cloud" : " · local";
            return $"{Name}{size}{ctx}{cloud}";
        }
    }
}
