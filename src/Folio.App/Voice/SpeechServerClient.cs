using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Folio.App.Voice;

public sealed record SpeechServerInfo(string Model, bool SpeaksDutch);

/// <summary>
/// Talks to a Chatterbox TTS Server on this computer (github.com/devnen/Chatterbox-TTS-Server).
/// A recorded voice is personal, so any other address is refused.
/// </summary>
public sealed class SpeechServerClient
{
    public const string DefaultAddress = "http://localhost:8004";

    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        // The first question loads the model, and a computer without a graphics card is slow.
        Timeout = TimeSpan.FromMinutes(10),
    };

    private readonly HttpClient _http;
    private readonly string _address;

    public SpeechServerClient(string? address, HttpClient? http = null)
    {
        _address = (string.IsNullOrWhiteSpace(address) ? DefaultAddress : address.Trim()).TrimEnd('/');
        if (!AppSettings.IsLoopbackAddress(_address))
        {
            throw new InvalidOperationException(
                "Folio sends your voice only to a speech server on this computer. Use an address such as " + DefaultAddress + ".");
        }

        _http = http ?? SharedClient;
    }

    /// <summary>Null when no speech server answers.</summary>
    public async Task<SpeechServerInfo?> FindAsync(CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(_address + "/api/model-info", limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            JsonElement root = json.RootElement;
            string model = root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!
                : "unknown";
            bool dutch = root.TryGetProperty("supported_languages", out var languages) &&
                         languages.ValueKind == JsonValueKind.Object &&
                         languages.TryGetProperty("nl", out _);
            return new SpeechServerInfo(model, dutch);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                   (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public async Task SendRecordingAsync(string wavPath, string serverFileName, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(await File.ReadAllBytesAsync(wavPath, cancellationToken));
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "files", serverFileName);
        using HttpResponseMessage response = await SendAsync(
            () => _http.PostAsync(_address + "/upload_reference", form, cancellationToken),
            cancellationToken);
        await EnsureOkAsync(response, "The speech server did not accept the recording", cancellationToken);
    }

    public async Task<byte[]> SpeakAsync(
        string text,
        string serverFileName,
        string language,
        CancellationToken cancellationToken = default)
    {
        string body = JsonSerializer.Serialize(new
        {
            text,
            voice_mode = "clone",
            reference_audio_filename = serverFileName,
            output_format = "wav",
            split_text = false,
            stream = false,
            language,
        });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await SendAsync(
            () => _http.PostAsync(_address + "/tts", content, cancellationToken),
            cancellationToken);
        await EnsureOkAsync(response, "The speech server could not read this part", cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<Task<HttpResponseMessage>> send,
        CancellationToken cancellationToken)
    {
        try
        {
            return await send();
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"No speech server answers at {_address}. Start it and try again.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("The speech server took longer than 10 minutes for one part.", ex);
        }
    }

    private static async Task EnsureOkAsync(HttpResponseMessage response, string problem, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string detail = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            using var json = JsonDocument.Parse(detail);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("detail", out var text))
            {
                detail = text.ToString();
            }
        }
        catch (JsonException)
        {
            // Not JSON; the plain answer is shown.
        }

        detail = detail.Length > 300 ? detail[..300] + "…" : detail;
        throw new InvalidOperationException(
            response.StatusCode == HttpStatusCode.ServiceUnavailable
                ? "The speech server is still loading its model. Wait a moment and try again."
                : $"{problem} ({(int)response.StatusCode}). {detail}".Trim());
    }
}
