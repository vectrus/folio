using System.Globalization;

namespace Folio.App.Ai;

/// <summary>
/// Known per-model completion (max output) token caps.
/// Used to clamp API requests and warn when Settings max exceeds a selected model.
/// </summary>
public static class AiModelLimits
{
    public const int DefaultRequestedMaxOutputTokens = 32_768;
    public const int MinOutputTokens = 1_024;
    public const int SettingsMaxOutputTokens = 128_000;

    /// <summary>Hard cap for completion tokens for this provider/model.</summary>
    public static int GetMaxOutputTokensCap(AiProvider provider, string? modelId) =>
        GetMaxOutputTokensCap(
            provider == AiProvider.OpenAi ? AiConnectionKind.OpenAi : AiConnectionKind.Anthropic,
            modelId);

    /// <summary>
    /// Caps come from the connection kind first. Model-name tables apply only to Anthropic and OpenAI.
    /// </summary>
    public static int GetMaxOutputTokensCap(AiConnectionKind kind, string? modelId)
    {
        string model = (modelId ?? string.Empty).Trim().ToLowerInvariant();
        return kind switch
        {
            AiConnectionKind.OpenAi => GetOpenAiCap(model),
            AiConnectionKind.Anthropic => GetAnthropicCap(model),
            _ => SettingsMaxOutputTokens,
        };
    }

    /// <summary>
    /// Clamp a user-requested max output to what the model accepts (and global min/max).
    /// </summary>
    public static int ClampOutputTokens(AiProvider provider, string? modelId, int requested) =>
        ClampOutputTokens(
            provider == AiProvider.OpenAi ? AiConnectionKind.OpenAi : AiConnectionKind.Anthropic,
            modelId,
            requested);

    public static int ClampOutputTokens(AiConnectionKind kind, string? modelId, int requested)
    {
        int cap = GetMaxOutputTokensCap(kind, modelId);
        int value = requested <= 0 ? Math.Min(DefaultRequestedMaxOutputTokens, cap) : requested;
        int effectiveCap = Math.Max(MinOutputTokens, Math.Min(cap, SettingsMaxOutputTokens));
        return Math.Clamp(value, MinOutputTokens, effectiveCap);
    }

    /// <summary>
    /// Human-readable warning when Settings max exceeds Model A and/or Model B caps,
    /// or when A/B caps differ enough that a shared setting is uneven.
    /// Null when nothing to warn about.
    /// </summary>
    public static string? DescribeOutputTokenCompatibility(
        AiProvider providerA,
        string? modelA,
        AiProvider providerB,
        string? modelB,
        int requestedMaxOutputTokens,
        AiProvider? providerC = null,
        string? modelC = null)
    {
        int requested = requestedMaxOutputTokens <= 0
            ? DefaultRequestedMaxOutputTokens
            : requestedMaxOutputTokens;

        string idA = string.IsNullOrWhiteSpace(modelA) ? "(unset)" : modelA.Trim();
        string idB = string.IsNullOrWhiteSpace(modelB) ? "(unset)" : modelB.Trim();
        int capA = GetMaxOutputTokensCap(providerA, modelA);
        int capB = GetMaxOutputTokensCap(providerB, modelB);
        bool includeC = providerC is not null;
        string idC = string.IsNullOrWhiteSpace(modelC) ? "(unset)" : modelC.Trim();
        int capC = includeC ? GetMaxOutputTokensCap(providerC!.Value, modelC) : capA;

        var parts = new List<string>();

        if (requested > capA)
        {
            parts.Add(
                $"Model A ({providerA} / {idA}) allows at most {FormatTokens(capA)} output tokens; " +
                $"your setting ({FormatTokens(requested)}) will be clamped for A.");
        }

        if (requested > capB)
        {
            parts.Add(
                $"Model B ({providerB} / {idB}) allows at most {FormatTokens(capB)} output tokens; " +
                $"your setting ({FormatTokens(requested)}) will be clamped for B.");
        }

        if (includeC && requested > capC)
        {
            parts.Add(
                $"Model C ({providerC} / {idC}) allows at most {FormatTokens(capC)} output tokens; " +
                $"your setting ({FormatTokens(requested)}) will be clamped for C.");
        }

        int lowest = includeC ? Math.Min(capA, Math.Min(capB, capC)) : Math.Min(capA, capB);
        int highest = includeC ? Math.Max(capA, Math.Max(capB, capC)) : Math.Max(capA, capB);
        if (lowest != highest && requested > lowest)
        {
            string lowerSlot = capA == lowest ? "A" : capB == lowest ? "B" : "C";
            string caps = includeC
                ? $"{FormatTokens(capA)} / {FormatTokens(capB)} / {FormatTokens(capC)}"
                : $"{FormatTokens(capA)} vs {FormatTokens(capB)}";
            parts.Add(
                $"Slot output caps differ ({caps}). " +
                $"For fair compare, set Max output tokens ≤ {FormatTokens(lowest)} (Model {lowerSlot}), " +
                "or rely on per-model auto-clamp.");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        // Deduplicate overlapping clamp + fairness notes while keeping order.
        return string.Join(" ", parts.Distinct(StringComparer.Ordinal));
    }

    private static int GetOpenAiCap(string model)
    {
        if (string.IsNullOrEmpty(model))
        {
            return 16_384;
        }

        // Reasoning models (high completion budgets).
        if (model.StartsWith("o3", StringComparison.Ordinal) ||
            model.StartsWith("o4", StringComparison.Ordinal))
        {
            return 100_000;
        }

        if (model.StartsWith("o1-mini", StringComparison.Ordinal))
        {
            return 65_536;
        }

        if (model.StartsWith("o1-preview", StringComparison.Ordinal))
        {
            return 32_768;
        }

        if (model.StartsWith("o1", StringComparison.Ordinal))
        {
            return 100_000;
        }

        // GPT-4.1 family — 32k output is typical.
        if (model.StartsWith("gpt-4.1", StringComparison.Ordinal))
        {
            return 32_768;
        }

        // gpt-4o / chatgpt-4o* — 16,384 (current aliases); early May 2024 snapshots were 4,096.
        if (model.StartsWith("gpt-4o-2024-05", StringComparison.Ordinal))
        {
            return 4_096;
        }

        if (model.StartsWith("gpt-4o", StringComparison.Ordinal) ||
            model.StartsWith("chatgpt-4o", StringComparison.Ordinal))
        {
            return 16_384;
        }

        if (model.StartsWith("gpt-4-turbo", StringComparison.Ordinal) ||
            model.Contains("gpt-4-1106", StringComparison.Ordinal) ||
            model.Contains("gpt-4-0125", StringComparison.Ordinal))
        {
            return 4_096;
        }

        if (model.StartsWith("gpt-4", StringComparison.Ordinal) ||
            model.StartsWith("gpt-3.5", StringComparison.Ordinal))
        {
            return 4_096;
        }

        // Unknown OpenAI chat model: prefer the gpt-4o-safe cap over the Anthropic-oriented default.
        return 16_384;
    }

    private static int GetAnthropicCap(string model)
    {
        if (string.IsNullOrEmpty(model))
        {
            return 64_000;
        }

        // Claude 3.5 — 8,192
        if (model.Contains("claude-3-5", StringComparison.Ordinal) ||
            model.Contains("claude-3.5", StringComparison.Ordinal))
        {
            return 8_192;
        }

        // Claude 3 (non-3.5) — 4,096
        if (model.Contains("claude-3-opus", StringComparison.Ordinal) ||
            model.Contains("claude-3-sonnet", StringComparison.Ordinal) ||
            model.Contains("claude-3-haiku", StringComparison.Ordinal))
        {
            return 4_096;
        }

        // Newer Claude 5.x families — up to 128k output in current docs.
        if (model.Contains("sonnet-5", StringComparison.Ordinal) ||
            model.Contains("opus-5", StringComparison.Ordinal) ||
            model.Contains("haiku-5", StringComparison.Ordinal) ||
            model.Contains("fable-5", StringComparison.Ordinal))
        {
            return 128_000;
        }

        // Opus 4 / 4.1 — 32k; Opus 4.5+ falls through to 64k below.
        if (model.Contains("opus-4.1", StringComparison.Ordinal) ||
            model.Contains("opus-4-1", StringComparison.Ordinal) ||
            model.Contains("opus-4-0", StringComparison.Ordinal) ||
            model.EndsWith("opus-4", StringComparison.Ordinal) ||
            model.Contains("opus-4-202", StringComparison.Ordinal))
        {
            return 32_768;
        }

        // Sonnet/Haiku/Opus 4.x (incl. 4.5+) and Claude 3.7 — 64k.
        if (model.Contains("sonnet-4", StringComparison.Ordinal) ||
            model.Contains("haiku-4", StringComparison.Ordinal) ||
            model.Contains("opus-4", StringComparison.Ordinal) ||
            model.Contains("claude-3-7", StringComparison.Ordinal))
        {
            return 64_000;
        }

        // App default / unknown newer Anthropic ids — allow high; request still clamped by settings max.
        return 128_000;
    }

    private static string FormatTokens(int value) =>
        value.ToString("N0", CultureInfo.InvariantCulture);
}
