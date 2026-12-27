namespace Folio.App.Ai;

public sealed class AiCoherenceService
{
    private const string SystemPrompt =
        "You revise combined Markdown documents so they read as one coherent piece. " +
        "Unify tone, fix duplicate H1s (demote later section titles when needed), " +
        "and add short bridge sentences between sections when helpful. " +
        "Do not invent facts. Preserve code fences, Mermaid diagrams, lists, links, and technical identifiers. " +
        "Return the COMPLETE Markdown document only — no preamble or explanation. " +
        "If the document is long, keep going until the full document is written.";

    public static IAiClient CreateClient(AppSettings settings, AiProvider provider, string modelId)
    {
        string key = settings.GetApiKey(provider);
        if (string.IsNullOrWhiteSpace(key))
        {
            string hint = provider == AiProvider.Anthropic
                ? "Set ANTHROPIC_API_KEY in your environment (Claude console / ant), or paste a key in Settings."
                : "Set OPENAI_API_KEY in your environment, or paste a key in Settings.";
            throw new InvalidOperationException($"No API key for {provider}. {hint}");
        }

        string model = settings.ResolveModelId(provider, modelId);
        // Clamp to this model's completion cap so shared Settings max (e.g. 32k) cannot
        // 400 against OpenAI gpt-4o (16k) or older Claude (8k) while leaving higher-cap models alone.
        int maxTokens = AiModelLimits.ClampOutputTokens(provider, model, settings.ClampMaxOutputTokens());
        int continuations = settings.ClampMaxOutputContinuations();

        return provider switch
        {
            AiProvider.OpenAi => new OpenAiClient(key, model, maxTokens, continuations),
            _ => new AnthropicClient(key, model, maxTokens, continuations),
        };
    }

    /// <summary>Combine AI uses the selected slot, defaulting to Model A.</summary>
    public static IAiClient CreateClient(AppSettings settings) =>
        CreateClient(settings, settings.NormalizeSlot(settings.CombineSlot), AiActivity.SummarizeAndCombine);

    public static IAiClient CreateClient(AppSettings settings, ModelSlot slot) =>
        CreateClient(settings, slot, AiActivity.SummarizeAndCombine);

    public static IAiClient CreateClient(AppSettings settings, ModelSlot slot, AiActivity activity) =>
        AiClients.Create(settings, slot, activity);

    public async Task<string> MakeCoherentAsync(
        string combinedMarkdown,
        AppSettings settings,
        CancellationToken cancellationToken = default,
        ModelSlot? slot = null)
    {
        if (string.IsNullOrWhiteSpace(combinedMarkdown))
        {
            throw new ArgumentException("Combined Markdown is empty.", nameof(combinedMarkdown));
        }

        int maxInput = settings.InputLimitForSlot(slot ?? settings.NormalizeSlot(settings.CombineSlot));
        if (combinedMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for the AI pass ({combinedMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings, or combine without AI.");
        }

        IAiClient client = CreateClient(settings, slot ?? settings.NormalizeSlot(settings.CombineSlot));
        string userPrompt =
            "Rewrite the following combined Markdown into one coherent document. " +
            "Return the full document end-to-end:\n\n" +
            combinedMarkdown;

        return await client.CompleteAsync(SystemPrompt, userPrompt, cancellationToken);
    }
}
