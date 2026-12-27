namespace Folio.App.Ai;

public enum AiConnectionKind
{
    Anthropic,
    OpenAi,
    Gemini,
    HuggingFace,
    Ollama,
    Guidance,
    OpenAiCompatible,
}

public enum AiKeyHeaderStyle
{
    None,
    Bearer,
    AnthropicApiKey,
}

/// <summary>
/// Where a model slot sends text: a named server, address, and optional key.
/// </summary>
public sealed class AiConnection
{
    public const string AnthropicId = "anthropic";
    public const string OpenAiId = "openai";
    public const string GeminiId = "gemini";
    public const string HuggingFaceId = "huggingface";
    public const string OllamaId = "ollama";

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AiConnectionKind Kind { get; set; } = AiConnectionKind.Anthropic;
    public string BaseAddress { get; set; } = string.Empty;
    public string ApiKeyProtected { get; set; } = string.Empty;
    public AiKeyHeaderStyle KeyHeaderStyle { get; set; } = AiKeyHeaderStyle.Bearer;
    public string EnvironmentVariableName { get; set; } = string.Empty;

    public bool NeedsApiKey => Kind is AiConnectionKind.Anthropic
        or AiConnectionKind.OpenAi
        or AiConnectionKind.Gemini
        or AiConnectionKind.HuggingFace
        or AiConnectionKind.Guidance;

    public bool IsBuiltIn =>
        string.Equals(Id, AnthropicId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Id, OpenAiId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Id, GeminiId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Id, HuggingFaceId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Id, OllamaId, StringComparison.OrdinalIgnoreCase);

    public static AiConnection CreateAnthropic() => new()
    {
        Id = AnthropicId,
        Name = "Anthropic",
        Kind = AiConnectionKind.Anthropic,
        BaseAddress = "https://api.anthropic.com",
        KeyHeaderStyle = AiKeyHeaderStyle.AnthropicApiKey,
        EnvironmentVariableName = "ANTHROPIC_API_KEY",
    };

    public static AiConnection CreateOpenAi() => new()
    {
        Id = OpenAiId,
        Name = "OpenAI",
        Kind = AiConnectionKind.OpenAi,
        BaseAddress = "https://api.openai.com/v1",
        KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
        EnvironmentVariableName = "OPENAI_API_KEY",
    };

    public static AiConnection CreateGemini() => new()
    {
        Id = GeminiId,
        Name = "Gemini",
        Kind = AiConnectionKind.Gemini,
        BaseAddress = "https://generativelanguage.googleapis.com/v1beta/openai/",
        KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
        EnvironmentVariableName = "GEMINI_API_KEY",
    };

    public static AiConnection CreateHuggingFace() => new()
    {
        Id = HuggingFaceId,
        Name = "Hugging Face",
        Kind = AiConnectionKind.HuggingFace,
        BaseAddress = "https://router.huggingface.co/v1",
        KeyHeaderStyle = AiKeyHeaderStyle.Bearer,
        EnvironmentVariableName = "HF_TOKEN",
    };

    public static AiConnection CreateOllama(string? baseAddress = null) => new()
    {
        Id = OllamaId,
        Name = "Ollama",
        Kind = AiConnectionKind.Ollama,
        BaseAddress = string.IsNullOrWhiteSpace(baseAddress) ? "http://localhost:11434" : baseAddress.Trim(),
        KeyHeaderStyle = AiKeyHeaderStyle.None,
    };

    public static string NewCustomId() => "custom-" + Guid.NewGuid().ToString("N");
}
