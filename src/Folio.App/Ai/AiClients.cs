using System.Net.Http;

namespace Folio.App.Ai;

/// <summary>Creates the client for one slot and activity.</summary>
public static class AiClients
{
    public delegate IAiClient SlotFactory(ModelSlot slot, AiActivity activity);

    /// <summary>Tests inject a fake handler. Production leaves this null.</summary>
    internal static HttpMessageHandler? HandlerOverrideForTests { get; set; }

    public static IAiClient Create(AppSettings settings, ModelSlot slot, AiActivity activity)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.EnsureConnections();

        AiConnection connection = settings.ConnectionOf(slot);
        string model = settings.ResolveModelId(settings.ProviderOf(slot), settings.ModelIdOf(slot));
        int maxTokens = settings.ClampMaxOutputTokensFor(slot);
        int continuations = settings.ClampMaxOutputContinuations();
        HttpClient? http = HandlerOverrideForTests is null
            ? null
            : new HttpClient(HandlerOverrideForTests, disposeHandler: false);
        AiResolvedRequest resolved = settings.ResolveRequest(slot, activity);

        if (connection.Kind == AiConnectionKind.Anthropic)
        {
            string key = settings.GetApiKey(connection);
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException(settings.DescribeSlotBlocker(slot));
            }

            return new AnthropicClient(key, model, maxTokens, continuations, http, resolved);
        }

        if (connection.Kind == AiConnectionKind.Ollama)
        {
            int ctx = settings.ContextTokensOf(slot);
            return new OllamaClient(
                string.IsNullOrWhiteSpace(connection.BaseAddress) ? settings.OllamaUrl : connection.BaseAddress,
                model,
                maxTokens,
                continuations,
                ctx,
                http,
                connection.Name,
                resolved);
        }

        string compatibleKey = settings.GetApiKey(connection);
        if (connection.NeedsApiKey && string.IsNullOrWhiteSpace(compatibleKey))
        {
            throw new InvalidOperationException(settings.DescribeSlotBlocker(slot));
        }

        if (string.IsNullOrWhiteSpace(compatibleKey))
        {
            compatibleKey = "none";
        }

        return new OpenAiClient(
            compatibleKey,
            model,
            maxTokens,
            continuations,
            http,
            connection.BaseAddress,
            connection.Name,
            connection.Kind,
            connection.KeyHeaderStyle,
            resolved);
    }
}
