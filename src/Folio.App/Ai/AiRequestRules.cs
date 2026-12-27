using System.Collections.Concurrent;

namespace Folio.App.Ai;

public enum TemperatureChoice
{
    Automatic,
    Precise,
    Balanced,
    Creative,
    Custom,
}

public enum EffortLevel
{
    ModelDefault,
    Low,
    Medium,
    High,
}

public sealed record AiResolvedRequest(
    double? Temperature,
    string TemperatureNote,
    string? Effort,
    string EffortNote)
{
    public string NotesFragment
    {
        get
        {
            string temp = Temperature is null
                ? TemperatureNote
                : $"temperature {Temperature.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            string effort = string.IsNullOrWhiteSpace(Effort) ? EffortNote : $"effort {Effort}";
            return $"{temp} · {effort}";
        }
    }
}

/// <summary>
/// One place for what a model accepts. Checked against provider docs on 27 December 2026.
/// </summary>
public static class AiRequestRules
{
    private static readonly ConcurrentDictionary<string, byte> SessionRejected = new(StringComparer.OrdinalIgnoreCase);

    public static string? LastNotice { get; private set; }

    public static void RememberRejected(AiConnectionKind kind, string model, string parameter)
    {
        SessionRejected[kind + "|" + model + "|" + parameter] = 0;
        LastNotice = $"{parameter} was refused by {model}. Folio removed it, retried once, and will leave it out for this session.";
    }

    public static bool WasRejected(AiConnectionKind kind, string model, string parameter) =>
        SessionRejected.ContainsKey(kind + "|" + model + "|" + parameter);

    public static AiResolvedRequest Resolve(
        AiConnectionKind kind,
        string? modelId,
        EffortLevel effort,
        AiActivity activity,
        TemperatureChoice choice,
        double customTemperature = 0.2)
    {
        string model = (modelId ?? string.Empty).Trim();
        string? effortValue = MapEffort(kind, model, effort, out string effortNote);
        double? temperature = ChooseTemperature(kind, activity, choice, customTemperature);
        string temperatureNote;

        if (WasRejected(kind, model, "temperature"))
        {
            temperature = null;
            temperatureNote = "temperature not supported";
        }
        else if (!AllowsTemperature(kind, model, effortValue, out string reason))
        {
            temperature = null;
            temperatureNote = reason;
        }
        else if (temperature is null)
        {
            temperatureNote = "temperature not sent";
        }
        else
        {
            temperatureNote = "temperature " + temperature.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (WasRejected(kind, model, "effort") || WasRejected(kind, model, "reasoning_effort") || WasRejected(kind, model, "think"))
        {
            effortValue = null;
            effortNote = "effort not supported";
        }

        return new AiResolvedRequest(temperature, temperatureNote, effortValue, effortNote);
    }

    public static bool AllowsTemperature(AiConnectionKind kind, string model, string? effortValue, out string reason)
    {
        model = model.ToLowerInvariant();
        if (kind == AiConnectionKind.Anthropic)
        {
            if (IsClaude47OrLater(model))
            {
                reason = "temperature not supported";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        if (kind == AiConnectionKind.OpenAi)
        {
            if (model.StartsWith("gpt-5.2", StringComparison.Ordinal) || model.StartsWith("gpt-5.1", StringComparison.Ordinal))
            {
                bool effortOff = string.IsNullOrWhiteSpace(effortValue) ||
                                 string.Equals(effortValue, "none", StringComparison.OrdinalIgnoreCase);
                if (!effortOff)
                {
                    reason = "temperature not supported while effort is on";
                    return false;
                }

                reason = string.Empty;
                return true;
            }

            if (model.StartsWith("gpt-5", StringComparison.Ordinal) ||
                model.StartsWith("o1", StringComparison.Ordinal) ||
                model.StartsWith("o3", StringComparison.Ordinal) ||
                model.StartsWith("o4", StringComparison.Ordinal))
            {
                reason = "temperature not supported";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    public static bool SupportsEffort(AiConnectionKind kind, string? modelId)
    {
        string model = (modelId ?? string.Empty).ToLowerInvariant();
        return kind switch
        {
            AiConnectionKind.Anthropic => IsClaude47OrLater(model) || model.Contains("sonnet-4") || model.Contains("opus-4"),
            AiConnectionKind.OpenAi => model.StartsWith("gpt-5") || model.StartsWith("o1") || model.StartsWith("o3") || model.StartsWith("o4"),
            AiConnectionKind.Gemini => true,
            AiConnectionKind.Ollama => true,
            _ => true,
        };
    }

    private static double? ChooseTemperature(
        AiConnectionKind kind,
        AiActivity activity,
        TemperatureChoice choice,
        double custom)
    {
        _ = activity;
        return choice switch
        {
            TemperatureChoice.Precise => 0.2,
            TemperatureChoice.Balanced => 0.7,
            TemperatureChoice.Creative => 1.0,
            TemperatureChoice.Custom => ClampCustom(kind, custom),
            _ => kind is AiConnectionKind.Anthropic or AiConnectionKind.Gemini ? null : 0.2,
        };
    }

    public static double ClampCustom(AiConnectionKind kind, double custom)
    {
        double max = kind == AiConnectionKind.Anthropic ? 1.0 : 2.0;
        return Math.Clamp(custom, 0, max);
    }

    public static string GeminiTemperatureWarning(AiConnectionKind kind, double? temperature)
    {
        if (kind == AiConnectionKind.Gemini && temperature is double value && value < 1.0)
        {
            return "Gemini works best near 1.0; lower values may loop.";
        }

        return string.Empty;
    }

    private static string? MapEffort(AiConnectionKind kind, string model, EffortLevel effort, out string note)
    {
        if (effort == EffortLevel.ModelDefault)
        {
            note = "effort model default";
            return null;
        }

        if (!SupportsEffort(kind, model))
        {
            note = "effort not supported";
            return null;
        }

        string value = effort switch
        {
            EffortLevel.Low => "low",
            EffortLevel.High => "high",
            _ => "medium",
        };
        note = "effort " + value;
        return value;
    }

    private static bool IsClaude47OrLater(string model) =>
        model.Contains("sonnet-5") ||
        model.Contains("opus-5") ||
        model.Contains("haiku-5") ||
        model.Contains("fable-5") ||
        model.Contains("4-7") ||
        model.Contains("4.7") ||
        model.Contains("sonnet-4-7") ||
        model.Contains("opus-4-7");
}
