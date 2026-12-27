using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Folio.App.Ai;

namespace Folio.App;

public enum AiProvider
{
    Anthropic,
    OpenAi,
}

/// <summary>
/// User settings persisted under %AppData%\Folio\settings.json.
/// Both Anthropic and OpenAI keys can be configured at once.
/// Model A / Model B / optional Model C are independent slots (same or different providers).
/// Dual-model rounds pick which two slots fill the A/B roles.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultAnthropicModel = "claude-sonnet-5-5";
    public const string DefaultOpenAiModel = "gpt-4o";

    private static readonly HashSet<string> RetiredAnthropicModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "claude-sonnet-4-5",
        "claude-sonnet-4-8",
        "claude-3-5-sonnet-20240620",
        "claude-3-5-sonnet-latest",
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>DPAPI-protected Anthropic API key (base64), or empty.</summary>
    public string AnthropicApiKeyProtected { get; set; } = string.Empty;

    /// <summary>DPAPI-protected OpenAI API key (base64), or empty.</summary>
    public string OpenAiApiKeyProtected { get; set; } = string.Empty;

    public AiProvider ModelAProvider { get; set; } = AiProvider.Anthropic;
    public string ModelAId { get; set; } = DefaultAnthropicModel;

    public AiProvider ModelBProvider { get; set; } = AiProvider.OpenAi;
    public string ModelBId { get; set; } = DefaultOpenAiModel;

    /// <summary>When true, Model C is available as a third slot for switching and Discuss.</summary>
    public bool ModelCEnabled { get; set; }

    public AiProvider ModelCProvider { get; set; } = AiProvider.Anthropic;
    public string ModelCId { get; set; } = DefaultAnthropicModel;

    public List<AiConnection> Connections { get; set; } = new();
    public string ModelAConnectionId { get; set; } = string.Empty;
    public string ModelBConnectionId { get; set; } = string.Empty;
    public string ModelCConnectionId { get; set; } = string.Empty;

    public int ModelAContextTokens { get; set; } = 16_384;
    public int ModelBContextTokens { get; set; } = 16_384;
    public int ModelCContextTokens { get; set; } = 16_384;

    /// <summary>0 means use the global Max output tokens.</summary>
    public int ModelAMaxOutputTokens { get; set; }
    public int ModelBMaxOutputTokens { get; set; }
    public int ModelCMaxOutputTokens { get; set; }

    public bool HttpAddressWarningAccepted { get; set; }

    public EffortLevel ModelAEffort { get; set; } = EffortLevel.ModelDefault;
    public EffortLevel ModelBEffort { get; set; } = EffortLevel.ModelDefault;
    public EffortLevel ModelCEffort { get; set; } = EffortLevel.ModelDefault;

    public TemperatureChoice CheckCritiqueTemperature { get; set; } = TemperatureChoice.Automatic;
    public TemperatureChoice SummarizeCombineTemperature { get; set; } = TemperatureChoice.Automatic;
    public TemperatureChoice ResearchTemperature { get; set; } = TemperatureChoice.Automatic;
    public TemperatureChoice IdeasTemperature { get; set; } = TemperatureChoice.Automatic;
    public TemperatureChoice WriteTemperature { get; set; } = TemperatureChoice.Automatic;
    public TemperatureChoice DiscussTemperature { get; set; } = TemperatureChoice.Automatic;

    public double CheckCritiqueCustomTemperature { get; set; } = 0.2;
    public double SummarizeCombineCustomTemperature { get; set; } = 0.2;
    public double ResearchCustomTemperature { get; set; } = 0.2;
    public double IdeasCustomTemperature { get; set; } = 0.2;
    public double WriteCustomTemperature { get; set; } = 0.2;
    public double DiscussCustomTemperature { get; set; } = 0.2;

    public ModelSlot ResearchPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot ResearchPartnerSlot { get; set; } = ModelSlot.B;
    public ModelSlot RedTeamPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot RedTeamPartnerSlot { get; set; } = ModelSlot.B;
    public ModelSlot BlogPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot BlogPartnerSlot { get; set; } = ModelSlot.B;

    /// <summary>Blog post works with one model. The second one takes part only when the person chose it.</summary>
    public bool BlogUsesSecondModel { get; set; }
    public ModelSlot SummarizePrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot SummarizePartnerSlot { get; set; } = ModelSlot.B;
    public ModelSlot CombineSlot { get; set; } = ModelSlot.A;

    /// <summary>Max characters of document/prompt body accepted for AI features.</summary>
    public int MaxInputCharacters { get; set; } = 200_000;

    /// <summary>Max tokens the model may generate per API call.</summary>
    public int MaxOutputTokens { get; set; } = 32_768;

    /// <summary>
    /// If the model hits max_tokens mid-document, automatically continue
    /// this many more times (helps long Combine AI rewrites).
    /// </summary>
    public int MaxOutputContinuations { get; set; } = 4;

    /// <summary>
    /// Optional custom library root. Empty = %AppData%\Folio\Library.
    /// </summary>
    public string LibraryRootPath { get; set; } = string.Empty;

    /// <summary>DPAPI-protected Tavily API key (base64), or empty.</summary>
    public string TavilyApiKeyProtected { get; set; } = string.Empty;

    /// <summary>DPAPI-protected Brave Search API key (base64), or empty.</summary>
    public string BraveApiKeyProtected { get; set; } = string.Empty;

    /// <summary>DPAPI-protected OpenAlex API key (base64), or empty. OpenAlex also works without one.</summary>
    public string OpenAlexApiKeyProtected { get; set; } = string.Empty;

    /// <summary>Optional full path to ocrmypdf(.exe). Empty = look on PATH and in Python Scripts folders.</summary>
    public string OcrmypdfPath { get; set; } = string.Empty;

    /// <summary>"auto" (default: Folio judges the engine and settings per PDF), "ocrmypdf" (Tesseract), "marker" (Marker/Surya), or "ollama" (local vision model); the last two fall back to OCRmyPDF.</summary>
    public string OcrEngine { get; set; } = "auto";

    /// <summary>Optional full path to marker_single(.exe). Empty = look on PATH and in Python Scripts folders.</summary>
    public string MarkerPath { get; set; } = string.Empty;

    /// <summary>Tesseract language codes joined with '+', e.g. "nld+eng".</summary>
    /// <summary>Ollama server used for vision-model OCR.</summary>
    public string OllamaUrl { get; set; } = "http://localhost:11434";

    /// <summary>Speech server that reads texts in the person's own voice. Only this computer is accepted.</summary>
    public string SpeechServerUrl { get; set; } = Voice.SpeechServerClient.DefaultAddress;
    /// <summary>Vision model (must be pulled in Ollama) used for OCR, for example qwen2.5vl:7b.</summary>
    public string OllamaVisionModel { get; set; } = "qwen2.5vl:7b";
    /// <summary>With the Ollama vision engine, crop figures out of scanned pages and link them in the Markdown.</summary>
    public bool OcrExtractFigures { get; set; } = true;
    public string OcrLanguages { get; set; } = "nld+eng";

    /// <summary>Optional folder with tessdata_best language files (sets TESSDATA_PREFIX for OCR runs).</summary>
    public string OcrTessdataPath { get; set; } = string.Empty;

    public int ClampMaxInputCharacters() =>
        Math.Clamp(MaxInputCharacters <= 0 ? 200_000 : MaxInputCharacters, 10_000, 2_000_000);

    public int ContextTokensOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBContextTokens,
        ModelSlot.C => ModelCContextTokens,
        _ => ModelAContextTokens,
    };

    public int InputLimitForSlot(ModelSlot slot)
    {
        int maxChars = ClampMaxInputCharacters();
        EnsureConnections();
        if (ConnectionOf(slot).Kind != AiConnectionKind.Ollama)
        {
            return maxChars;
        }

        int ctx = Math.Clamp(ContextTokensOf(slot) <= 0 ? 16_384 : ContextTokensOf(slot), 512, 1_000_000);
        int outputReserve = Math.Min(ctx / 4, ClampMaxOutputTokensFor(slot));
        int fit = Math.Max(0, ctx - outputReserve) * 3;
        return Math.Min(maxChars, Math.Max(1_000, fit));
    }

    public int InputLimitForPair(ModelPair pair) =>
        Math.Min(InputLimitForSlot(pair.Primary), InputLimitForSlot(pair.Partner));

    public EffortLevel EffortOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBEffort,
        ModelSlot.C => ModelCEffort,
        _ => ModelAEffort,
    };

    public TemperatureChoice TemperatureChoiceOf(AiActivity activity) => activity switch
    {
        AiActivity.CheckAndCritique => CheckCritiqueTemperature,
        AiActivity.SummarizeAndCombine => SummarizeCombineTemperature,
        AiActivity.Research => ResearchTemperature,
        AiActivity.Ideas => IdeasTemperature,
        AiActivity.Write => WriteTemperature,
        _ => DiscussTemperature,
    };

    public double CustomTemperatureOf(AiActivity activity) => activity switch
    {
        AiActivity.CheckAndCritique => CheckCritiqueCustomTemperature,
        AiActivity.SummarizeAndCombine => SummarizeCombineCustomTemperature,
        AiActivity.Research => ResearchCustomTemperature,
        AiActivity.Ideas => IdeasCustomTemperature,
        AiActivity.Write => WriteCustomTemperature,
        _ => DiscussCustomTemperature,
    };

    public AiResolvedRequest ResolveRequest(ModelSlot slot, AiActivity activity)
    {
        EnsureConnections();
        AiConnection connection = ConnectionOf(slot);
        return AiRequestRules.Resolve(
            connection.Kind,
            ModelIdOf(slot),
            EffortOf(slot),
            activity,
            TemperatureChoiceOf(activity),
            CustomTemperatureOf(activity));
    }

    public string DescribeSentParameters(ModelSlot slot, AiActivity activity) =>
        ResolveRequest(slot, activity).NotesFragment;

    public string? RefuseIfGuidanceDoesNotFit(ModelSlot slot, string? guidance)
    {
        int limit = InputLimitForSlot(slot);
        // Beside the guidance there must be room for a question and a useful piece of text.
        int needed = (guidance?.Length ?? 0) + 1_500;
        if (needed > limit)
        {
            return $"Guidance, MORAL.md, and a question need {needed:N0} characters, but Model {NormalizeSlot(slot).Letter()} can take {limit:N0}. Raise the local context size or shorten the guidance.";
        }

        return null;
    }

    public int ClampMaxOutputTokens() =>
        Math.Clamp(
            MaxOutputTokens <= 0 ? AiModelLimits.DefaultRequestedMaxOutputTokens : MaxOutputTokens,
            AiModelLimits.MinOutputTokens,
            AiModelLimits.SettingsMaxOutputTokens);

    /// <summary>
    /// Effective max output tokens for a provider/model after applying known model caps.
    /// </summary>
    public int ClampMaxOutputTokensFor(AiProvider provider, string? modelId) =>
        AiModelLimits.ClampOutputTokens(provider, ResolveModelId(provider, modelId), ClampMaxOutputTokens());

    public int SlotMaxOutputTokens(ModelSlot slot)
    {
        int requested = NormalizeSlot(slot) switch
        {
            ModelSlot.B => ModelBMaxOutputTokens,
            ModelSlot.C => ModelCMaxOutputTokens,
            _ => ModelAMaxOutputTokens,
        };
        return requested > 0 ? requested : ClampMaxOutputTokens();
    }

    public int ClampMaxOutputTokensFor(ModelSlot slot)
    {
        EnsureConnections();
        AiConnection connection = ConnectionOf(slot);
        return AiModelLimits.ClampOutputTokens(
            connection.Kind,
            ResolveModelId(ProviderOf(slot), ModelIdOf(slot)),
            SlotMaxOutputTokens(slot));
    }

    public int ClampMaxOutputContinuations() =>
        Math.Clamp(MaxOutputContinuations < 0 ? 4 : MaxOutputContinuations, 0, 20);

    // ---- Legacy fields (still deserialized for migration) ----
    public AiProvider AiProvider { get; set; } = AiProvider.Anthropic;
    public string AnthropicModel { get; set; } = DefaultAnthropicModel;
    public string OpenAiModel { get; set; } = DefaultOpenAiModel;

    [JsonIgnore]
    public string ModelADisplay => ConnectionAndModel(ModelSlot.A);

    [JsonIgnore]
    public string ModelBDisplay => ConnectionAndModel(ModelSlot.B);

    [JsonIgnore]
    public string ModelCDisplay => ConnectionAndModel(ModelSlot.C);

    public string ResolveModelId(AiProvider provider, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        return provider == AiProvider.OpenAi ? DefaultOpenAiModel : DefaultAnthropicModel;
    }

    public string GetApiKey(AiProvider provider)
    {
        string? fromEnv = provider switch
        {
            AiProvider.OpenAi => Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
            _ => Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"),
        };

        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        return provider switch
        {
            AiProvider.OpenAi => SecretStore.Unprotect(OpenAiApiKeyProtected),
            _ => SecretStore.Unprotect(AnthropicApiKeyProtected),
        };
    }

    public string DescribeKeySource(AiProvider provider)
    {
        string envName = provider == AiProvider.OpenAi ? "OPENAI_API_KEY" : "ANTHROPIC_API_KEY";
        string? fromEnv = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return $"{envName} (environment)";
        }

        if (!string.IsNullOrWhiteSpace(GetApiKey(provider)))
        {
            return "Settings (saved key)";
        }

        return "none";
    }

    public void SetApiKey(AiProvider provider, string plaintext)
    {
        string protectedValue = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);
        if (provider == AiProvider.OpenAi)
        {
            OpenAiApiKeyProtected = protectedValue;
        }
        else
        {
            AnthropicApiKeyProtected = protectedValue;
        }
    }

    public bool HasApiKey(AiProvider provider) =>
        !string.IsNullOrWhiteSpace(GetApiKey(provider));

    public bool HasKeyForSlot(AiProvider provider) => HasApiKey(provider);

    public bool CanUseModelA() => CanUseSlot(ModelSlot.A);

    public bool CanUseModelB() => CanUseSlot(ModelSlot.B);

    public bool CanUseModelC() => ModelCEnabled && CanUseSlot(ModelSlot.C);

    public bool CanUseAnyModel() => CanUseModelA() || CanUseModelB() || CanUseModelC();

    /// <summary>True when at least two configured slots are ready, so a dual-model round can start.</summary>
    public bool CanRedTeam() => UsableSlots().Count >= 2;

    public bool CanUseSlot(ModelSlot slot) =>
        IsSlotConfigured(slot) && IsSlotReady(slot);

    public bool IsSlotReady(ModelSlot slot)
    {
        EnsureConnections();
        AiConnection connection = ConnectionOf(slot);
        if (string.IsNullOrWhiteSpace(EffectiveBaseAddress(connection)))
        {
            return false;
        }

        return !connection.NeedsApiKey || !string.IsNullOrWhiteSpace(GetApiKey(connection));
    }

    public string DescribeSlotBlocker(ModelSlot slot)
    {
        if (!IsSlotConfigured(slot))
        {
            return "Enable Model C under Edit → Settings…";
        }

        EnsureConnections();
        AiConnection connection = ConnectionOf(slot);
        string letter = NormalizeSlot(slot).Letter();
        if (string.IsNullOrWhiteSpace(EffectiveBaseAddress(connection)))
        {
            return $"Set an address for Model {letter} ({connection.Name}) under Edit → Settings…";
        }

        if (connection.NeedsApiKey && string.IsNullOrWhiteSpace(GetApiKey(connection)))
        {
            return $"Configure an API key for Model {letter} ({connection.Name}) under Edit → Settings…";
        }

        return string.Empty;
    }

    public void EnsureConnections()
    {
        Connections ??= new List<AiConnection>();
        EnsureBuiltIn(AiConnection.CreateAnthropic());
        EnsureBuiltIn(AiConnection.CreateOpenAi());
        EnsureBuiltIn(AiConnection.CreateGemini());
        EnsureBuiltIn(AiConnection.CreateHuggingFace());
        EnsureBuiltIn(AiConnection.CreateOllama(OllamaUrl));

        AiConnection ollama = Connections.First(c =>
            string.Equals(c.Id, AiConnection.OllamaId, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(OllamaUrl))
        {
            ollama.BaseAddress = OllamaUrl.Trim();
        }

        if (string.IsNullOrWhiteSpace(ModelAConnectionId))
        {
            ModelAConnectionId = ConnectionIdFromProvider(ModelAProvider);
        }

        if (string.IsNullOrWhiteSpace(ModelBConnectionId))
        {
            ModelBConnectionId = ConnectionIdFromProvider(ModelBProvider);
        }

        if (string.IsNullOrWhiteSpace(ModelCConnectionId))
        {
            ModelCConnectionId = ConnectionIdFromProvider(ModelCProvider);
        }
    }

    public AiConnection ConnectionOf(ModelSlot slot)
    {
        EnsureConnections();
        string id = NormalizeSlot(slot) switch
        {
            ModelSlot.B => ModelBConnectionId,
            ModelSlot.C => ModelCConnectionId,
            _ => ModelAConnectionId,
        };

        AiConnection? found = Connections.FirstOrDefault(c =>
            string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        if (found is not null)
        {
            return found;
        }

        AiProvider fallback = NormalizeSlot(slot) switch
        {
            ModelSlot.B => ModelBProvider,
            ModelSlot.C => ModelCProvider,
            _ => ModelAProvider,
        };
        return fallback == AiProvider.OpenAi
            ? Connections.First(c => c.Id == AiConnection.OpenAiId)
            : Connections.First(c => c.Id == AiConnection.AnthropicId);
    }

    public string GetApiKey(AiConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (!string.IsNullOrWhiteSpace(connection.EnvironmentVariableName))
        {
            string? fromNamed = Environment.GetEnvironmentVariable(connection.EnvironmentVariableName);
            if (!string.IsNullOrWhiteSpace(fromNamed))
            {
                return fromNamed.Trim();
            }
        }

        if (string.Equals(connection.Id, AiConnection.AnthropicId, StringComparison.OrdinalIgnoreCase))
        {
            return GetApiKey(AiProvider.Anthropic);
        }

        if (string.Equals(connection.Id, AiConnection.OpenAiId, StringComparison.OrdinalIgnoreCase))
        {
            return GetApiKey(AiProvider.OpenAi);
        }

        return SecretStore.Unprotect(connection.ApiKeyProtected);
    }

    public void SetConnectionApiKey(AiConnection connection, string plaintext)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.Equals(connection.Id, AiConnection.AnthropicId, StringComparison.OrdinalIgnoreCase))
        {
            SetApiKey(AiProvider.Anthropic, plaintext);
            return;
        }

        if (string.Equals(connection.Id, AiConnection.OpenAiId, StringComparison.OrdinalIgnoreCase))
        {
            SetApiKey(AiProvider.OpenAi, plaintext);
            return;
        }

        connection.ApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);
    }

    private void EnsureBuiltIn(AiConnection builtIn)
    {
        if (Connections.Any(c => string.Equals(c.Id, builtIn.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Connections.Add(builtIn);
    }

    private static string ConnectionIdFromProvider(AiProvider provider) =>
        provider == AiProvider.OpenAi ? AiConnection.OpenAiId : AiConnection.AnthropicId;

    private string EffectiveBaseAddress(AiConnection connection)
    {
        if (connection.Kind == AiConnectionKind.Ollama && string.IsNullOrWhiteSpace(connection.BaseAddress))
        {
            return OllamaUrl;
        }

        return connection.BaseAddress ?? string.Empty;
    }

    public bool CanUsePair(ModelPair pair) =>
        pair.IsDistinct && CanUseSlot(pair.Primary) && CanUseSlot(pair.Partner);

    public bool IsSlotConfigured(ModelSlot slot) =>
        slot != ModelSlot.C || ModelCEnabled;

    public IReadOnlyList<ModelSlot> ConfiguredSlots()
    {
        var slots = new List<ModelSlot> { ModelSlot.A, ModelSlot.B };
        if (ModelCEnabled)
        {
            slots.Add(ModelSlot.C);
        }

        return slots;
    }

    public IReadOnlyList<ModelSlot> UsableSlots() =>
        ConfiguredSlots().Where(CanUseSlot).ToList();

    public ModelSlot NormalizeSlot(ModelSlot slot) =>
        IsSlotConfigured(slot) ? slot : ModelSlot.A;

    public AiProvider ProviderOf(ModelSlot slot)
    {
        EnsureConnections();
        AiConnectionKind kind = ConnectionOf(slot).Kind;
        if (kind == AiConnectionKind.OpenAi)
        {
            return AiProvider.OpenAi;
        }

        if (kind == AiConnectionKind.Anthropic)
        {
            return AiProvider.Anthropic;
        }

        return NormalizeSlot(slot) switch
        {
            ModelSlot.B => ModelBProvider is AiProvider.OpenAi or AiProvider.Anthropic ? ModelBProvider : AiProvider.Anthropic,
            ModelSlot.C => ModelCProvider is AiProvider.OpenAi or AiProvider.Anthropic ? ModelCProvider : AiProvider.Anthropic,
            _ => ModelAProvider is AiProvider.OpenAi or AiProvider.Anthropic ? ModelAProvider : AiProvider.Anthropic,
        };
    }

    public string ModelIdOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBId,
        ModelSlot.C => ModelCId,
        _ => ModelAId,
    };

    public string ConnectionAndModel(ModelSlot slot)
    {
        EnsureConnections();
        ModelSlot resolved = NormalizeSlot(slot);
        AiConnection connection = ConnectionOf(resolved);
        string local = connection.Kind == AiConnectionKind.Ollama ? ", local" : string.Empty;
        return $"{connection.Name} / {ResolveModelId(ProviderOf(resolved), ModelIdOf(resolved))}{local}";
    }

    public string DisplayOf(ModelSlot slot)
    {
        ModelSlot resolved = NormalizeSlot(slot);
        return $"{resolved.Letter()} / {ConnectionAndModel(resolved)}";
    }

    public string RoleDisplay(ModelSlot slot) =>
        $"{NormalizeSlot(slot).Letter()} ({ConnectionAndModel(slot)})";

    public string DescribeUsedFor(ModelSlot slot)
    {
        ModelSlot resolved = NormalizeSlot(slot);
        var parts = new List<string>();
        if (ResearchPrimarySlot == resolved)
        {
            parts.Add("Research (primary)");
        }

        if (ResearchPartnerSlot == resolved)
        {
            parts.Add("Research (partner)");
        }

        if (RedTeamPrimarySlot == resolved)
        {
            parts.Add("Red-team (primary)");
        }

        if (RedTeamPartnerSlot == resolved)
        {
            parts.Add("Red-team (partner)");
        }

        if (BlogPrimarySlot == resolved)
        {
            parts.Add("Blog draft");
        }

        if (BlogUsesSecondModel && BlogPartnerSlot == resolved)
        {
            parts.Add("Blog check");
        }

        if (SummarizePrimarySlot == resolved)
        {
            parts.Add("Summarize");
        }

        if (SummarizePartnerSlot == resolved)
        {
            parts.Add("Summarize check");
        }

        if (CombineSlot == resolved)
        {
            parts.Add("Combine AI");
        }

        if (IsSlotConfigured(resolved))
        {
            parts.Add("Discuss");
            parts.Add("Edit selection");
        }

        return parts.Count == 0 ? "Not used by a saved pair yet." : string.Join(", ", parts);
    }

    public string DescribeRequestPreview(ModelSlot slot, AiActivity activity)
    {
        EnsureConnections();
        AiConnection connection = ConnectionOf(slot);
        AiResolvedRequest resolved = ResolveRequest(slot, activity);
        string local = connection.Kind == AiConnectionKind.Ollama ? " · local" : string.Empty;
        string gemini = AiRequestRules.GeminiTemperatureWarning(connection.Kind, resolved.Temperature);
        string warning = string.IsNullOrWhiteSpace(gemini) ? string.Empty : " · " + gemini;
        return
            $"Connection: {connection.Name}{local}\n" +
            $"Server: {connection.BaseAddress}\n" +
            $"Model: {ModelIdOf(slot)}\n" +
            $"{resolved.TemperatureNote}\n" +
            $"{resolved.EffortNote}\n" +
            $"Input limit: {InputLimitForSlot(slot):N0} characters\n" +
            $"Output limit: {ClampMaxOutputTokensFor(slot):N0} tokens{warning}";
    }

    public IReadOnlyList<ModelSlot> SlotsUsingConnection(string connectionId) =>
        ConfiguredSlots()
            .Where(slot => string.Equals(ConnectionIdOf(slot), connectionId, StringComparison.OrdinalIgnoreCase))
            .ToList();

    public string ConnectionIdOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBConnectionId,
        ModelSlot.C => ModelCConnectionId,
        _ => ModelAConnectionId,
    };

    public void SetConnectionId(ModelSlot slot, string connectionId)
    {
        switch (NormalizeSlot(slot))
        {
            case ModelSlot.B:
                ModelBConnectionId = connectionId;
                break;
            case ModelSlot.C:
                ModelCConnectionId = connectionId;
                break;
            default:
                ModelAConnectionId = connectionId;
                break;
        }
    }

    public void SetModelId(ModelSlot slot, string modelId)
    {
        switch (NormalizeSlot(slot))
        {
            case ModelSlot.B:
                ModelBId = modelId;
                break;
            case ModelSlot.C:
                ModelCId = modelId;
                break;
            default:
                ModelAId = modelId;
                break;
        }
    }

    public bool TryRemoveConnection(string connectionId, string? replacementId, out string error)
    {
        EnsureConnections();
        error = string.Empty;
        AiConnection? connection = Connections.FirstOrDefault(c =>
            string.Equals(c.Id, connectionId, StringComparison.OrdinalIgnoreCase));
        if (connection is null)
        {
            error = "That connection is already gone.";
            return false;
        }

        if (connection.IsBuiltIn)
        {
            error = "Built-in connections stay. You can clear their key instead.";
            return false;
        }

        IReadOnlyList<ModelSlot> used = SlotsUsingConnection(connectionId);
        if (used.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(replacementId) ||
                string.Equals(replacementId, connectionId, StringComparison.OrdinalIgnoreCase) ||
                Connections.All(c => !string.Equals(c.Id, replacementId, StringComparison.OrdinalIgnoreCase)))
            {
                error = "Slots " + string.Join(", ", used.Select(s => s.Letter())) +
                        " use this connection. Choose another connection for them first.";
                return false;
            }

            foreach (ModelSlot slot in used)
            {
                SetConnectionId(slot, replacementId);
            }
        }

        Connections.Remove(connection);
        return true;
    }

    /// <summary>
    /// True when the text for this slot stays on this computer. An Ollama connection can still point to
    /// another machine or to an Ollama cloud model, so the kind of connection is not enough.
    /// </summary>
    public bool IsLocalSlot(ModelSlot slot)
    {
        AiConnection connection = ConnectionOf(slot);
        if (connection.Kind == AiConnectionKind.Anthropic)
        {
            return false;
        }

        string address = string.IsNullOrWhiteSpace(connection.BaseAddress) && connection.Kind == AiConnectionKind.Ollama
            ? OllamaUrl
            : connection.BaseAddress;
        return IsLoopbackAddress(address) &&
               !ModelIdOf(slot).Contains("cloud", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Where the text of a round goes, for the line above every session.</summary>
    public string DescribeDestination(ModelPair pair)
    {
        string Name(ModelSlot slot) =>
            ConnectionOf(slot).Name + (IsLocalSlot(slot) ? " (this computer)" : " (internet)");
        return string.Join(" and ", new[] { Name(pair.Primary), Name(pair.Partner) }.Distinct());
    }

    public static bool IsLoopbackAddress(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryValidateConnectionAddress(string? address, out string error, out bool httpWarning)
    {
        error = string.Empty;
        httpWarning = false;
        if (string.IsNullOrWhiteSpace(address) ||
            !Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            error = "Enter an http or https address.";
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps || IsLoopbackAddress(address))
        {
            return true;
        }

        httpWarning = true;
        return true;
    }

    public ModelPair ClampPair(ModelSlot primary, ModelSlot partner)
    {
        ModelSlot a = NormalizeSlot(primary);
        ModelSlot b = NormalizeSlot(partner);
        if (a == b)
        {
            b = ConfiguredSlots().FirstOrDefault(slot => slot != a);
            if (b == a)
            {
                b = a == ModelSlot.A ? ModelSlot.B : ModelSlot.A;
            }
        }

        return new ModelPair(a, b);
    }

    public ModelPair ResearchPair() => ClampPair(ResearchPrimarySlot, ResearchPartnerSlot);

    public ModelPair RedTeamPair() => ClampPair(RedTeamPrimarySlot, RedTeamPartnerSlot);

    public ModelPair BlogPair() => ClampPair(BlogPrimarySlot, BlogPartnerSlot);

    public ModelPair SummarizePair() => ClampPair(SummarizePrimarySlot, SummarizePartnerSlot);

    public void RememberResearchPair(ModelPair pair)
    {
        ResearchPrimarySlot = pair.Primary;
        ResearchPartnerSlot = pair.Partner;
    }

    public void RememberRedTeamPair(ModelPair pair)
    {
        RedTeamPrimarySlot = pair.Primary;
        RedTeamPartnerSlot = pair.Partner;
    }

    public void RememberBlogPair(ModelPair pair)
    {
        BlogPrimarySlot = pair.Primary;
        BlogPartnerSlot = pair.Partner;
    }

    public void RememberSummarizePair(ModelPair pair)
    {
        SummarizePrimarySlot = pair.Primary;
        SummarizePartnerSlot = pair.Partner;
    }

    public string GetTavilyApiKey()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("TAVILY_API_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        return SecretStore.Unprotect(TavilyApiKeyProtected);
    }

    public string GetBraveApiKey()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("BRAVE_API_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        return SecretStore.Unprotect(BraveApiKeyProtected);
    }

    public string GetOpenAlexApiKey()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("OPENALEX_API_KEY");
        return string.IsNullOrWhiteSpace(fromEnv) ? SecretStore.Unprotect(OpenAlexApiKeyProtected) : fromEnv.Trim();
    }

    public void SetTavilyApiKey(string plaintext) =>
        TavilyApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);

    public void SetBraveApiKey(string plaintext) =>
        BraveApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);

    public void SetOpenAlexApiKey(string plaintext) =>
        OpenAlexApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);

    public bool HasTavilyKey() => !string.IsNullOrWhiteSpace(GetTavilyApiKey());

    public bool HasBraveKey() => !string.IsNullOrWhiteSpace(GetBraveApiKey());

    /// <summary>
    /// Web search is always available: without Tavily/Brave keys (or when they fail) Folio
    /// falls back to keyless DuckDuckGo and Wikipedia. Both also searches scholarly article indexes.
    /// Use HasTavilyKey/HasBraveKey to ask about keys.
    /// </summary>
    public bool CanWebSearch() => true;

    public string DescribeTavilyKeySource()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAVILY_API_KEY")))
        {
            return "TAVILY_API_KEY (environment)";
        }

        return HasTavilyKey() ? "Settings (saved key)" : "none";
    }

    public string DescribeBraveKeySource()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BRAVE_API_KEY")))
        {
            return "BRAVE_API_KEY (environment)";
        }

        return HasBraveKey() ? "Settings (saved key)" : "none";
    }

    public string DescribeOpenAlexKeySource()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENALEX_API_KEY")))
        {
            return "OPENALEX_API_KEY (environment)";
        }

        return string.IsNullOrWhiteSpace(GetOpenAlexApiKey()) ? "none" : "Settings (saved key)";
    }

    private static readonly object IoGate = new();
    private static string? _settingsDirectoryOverride;
    private static bool _blockOverwrite;

    /// <summary>
    /// Set when Load could not read settings.json and recovered from backup,
    /// or kept the unreadable file and started with defaults.
    /// </summary>
    public static string? LastLoadWarning { get; private set; }

    public static string? ConsumeLoadWarning()
    {
        lock (IoGate)
        {
            string? warning = LastLoadWarning;
            LastLoadWarning = null;
            return warning;
        }
    }

    public static string DefaultLibraryRoot => Path.Combine(SettingsDirectory, "Library");

    /// <summary>
    /// Resolves the library root: usable custom path, otherwise AppData default.
    /// </summary>
    public static string EffectiveLibraryRoot(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            try
            {
                string full = Path.GetFullPath(configuredPath.Trim());
                Directory.CreateDirectory(full);
                return full;
            }
            catch
            {
                // fall through to default
            }
        }

        Directory.CreateDirectory(DefaultLibraryRoot);
        return DefaultLibraryRoot;
    }

    public string ResolveLibraryRoot() => EffectiveLibraryRoot(LibraryRootPath);

    public static string SettingsDirectory =>
        string.IsNullOrWhiteSpace(_settingsDirectoryOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Folio")
            : _settingsDirectoryOverride;

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static string SettingsBackupPath => SettingsPath + ".bak";

    public static string SettingsTempPath => SettingsPath + ".tmp";

    /// <summary>
    /// Points settings I/O at another folder. Tests use this so they never touch %AppData%\Folio.
    /// Pass null to restore the real folder.
    /// </summary>
    internal static void UseSettingsDirectoryForTests(string? directory)
    {
        lock (IoGate)
        {
            _settingsDirectoryOverride = string.IsNullOrWhiteSpace(directory) ? null : directory;
            LastLoadWarning = null;
            _blockOverwrite = false;
        }
    }

    internal AppSettings Clone()
    {
        string json = JsonSerializer.Serialize(this, JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }

    public static AppSettings Load()
    {
        if (string.IsNullOrWhiteSpace(_settingsDirectoryOverride))
        {
            LegacyDataMigrator.MigrateIfNeeded();
        }

        lock (IoGate)
        {
            if (TryReadSettings(SettingsPath, out AppSettings? primary) && primary is not null)
            {
                _blockOverwrite = false;
                string originalJson = ReadAllTextShared(SettingsPath);
                if (!originalJson.Contains("\"ModelAConnectionId\"", StringComparison.Ordinal))
                {
                    TryBackupPreProviders();
                }

                primary.Migrate();
                primary.PersistConnectionsIfNeeded(originalJson);
                return primary;
            }

            bool primaryPresent = File.Exists(SettingsPath);
            if (TryReadSettings(SettingsBackupPath, out AppSettings? backup) && backup is not null)
            {
                try
                {
                    WriteAtomically(ReadAllTextShared(SettingsBackupPath), keepBackup: false);
                }
                catch
                {
                    // Keep serving the backup even if restoring settings.json fails.
                }

                LastLoadWarning =
                    "Folio could not read settings.json and restored the previous copy from settings.json.bak. " +
                    "Saved keys were kept.";
                _blockOverwrite = false;
                string backupJson = ReadAllTextShared(SettingsBackupPath);
                backup.Migrate();
                backup.PersistConnectionsIfNeeded(backupJson);
                return backup;
            }

            if (primaryPresent || File.Exists(SettingsBackupPath))
            {
                string? kept = QuarantineUnreadableFiles();
                _blockOverwrite = kept is null && File.Exists(SettingsPath);
                LastLoadWarning = kept is null
                    ? "Folio could not read settings.json and could not move it aside. " +
                      "The unreadable file was left in place, and Folio will not overwrite it. Starting with defaults."
                    : "Folio could not read settings.json. The unreadable file was kept as " +
                      Path.GetFileName(kept) +
                      ". Saved keys are in that file. Folio started with defaults and did not overwrite it.";
            }

            return new AppSettings();
        }
    }

    private static bool TryReadSettings(string path, out AppSettings? settings)
    {
        settings = null;
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            string json = ReadAllTextShared(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return settings is not null;
        }
        catch
        {
            settings = null;
            return false;
        }
    }

    private static string? QuarantineUnreadableFiles()
    {
        string? keptPrimary = QuarantineIfPresent(SettingsPath);
        QuarantineIfPresent(SettingsBackupPath);
        return keptPrimary;
    }

    private static string? QuarantineIfPresent(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string dest = Path.Combine(SettingsDirectory, $"settings.unreadable-{stamp}.json");
            int n = 1;
            while (File.Exists(dest))
            {
                dest = Path.Combine(SettingsDirectory, $"settings.unreadable-{stamp}-{n}.json");
                n++;
            }

            File.Move(path, dest);
            return dest;
        }
        catch
        {
            return null;
        }
    }

    public void Migrate()
    {
        bool changed = false;
        bool missingConnections = Connections is null || Connections.Count == 0 ||
            string.IsNullOrWhiteSpace(ModelAConnectionId) ||
            string.IsNullOrWhiteSpace(ModelBConnectionId);
        EnsureConnections();
        if (missingConnections)
        {
            changed = true;
        }

        // First load after dual-slot feature: seed A/B from legacy single-provider fields
        // when ModelAId still looks like defaults-only and legacy AnthropicModel was customized.
        if (string.IsNullOrWhiteSpace(ModelAId) || ModelAId == DefaultAnthropicModel)
        {
            if (AiProvider == AiProvider.Anthropic &&
                !string.IsNullOrWhiteSpace(AnthropicModel) &&
                AnthropicModel != DefaultAnthropicModel)
            {
                ModelAProvider = AiProvider.Anthropic;
                ModelAId = AnthropicModel;
                changed = true;
            }
            else if (AiProvider == AiProvider.OpenAi)
            {
                ModelAProvider = AiProvider.OpenAi;
                ModelAId = string.IsNullOrWhiteSpace(OpenAiModel) ? DefaultOpenAiModel : OpenAiModel;
                changed = true;
            }
        }

        if (string.IsNullOrWhiteSpace(ModelBId))
        {
            ModelBProvider = ModelAProvider == AiProvider.Anthropic ? AiProvider.OpenAi : AiProvider.Anthropic;
            ModelBId = ModelBProvider == AiProvider.OpenAi ? DefaultOpenAiModel : DefaultAnthropicModel;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(ModelCId))
        {
            ModelCId = ModelCProvider == AiProvider.OpenAi ? DefaultOpenAiModel : DefaultAnthropicModel;
            changed = true;
        }

        ModelPair research = ClampPair(ResearchPrimarySlot, ResearchPartnerSlot);
        if (research.Primary != ResearchPrimarySlot || research.Partner != ResearchPartnerSlot)
        {
            RememberResearchPair(research);
            changed = true;
        }

        ModelPair redTeam = ClampPair(RedTeamPrimarySlot, RedTeamPartnerSlot);
        if (redTeam.Primary != RedTeamPrimarySlot || redTeam.Partner != RedTeamPartnerSlot)
        {
            RememberRedTeamPair(redTeam);
            changed = true;
        }

        ModelPair blog = ClampPair(BlogPrimarySlot, BlogPartnerSlot);
        if (blog.Primary != BlogPrimarySlot || blog.Partner != BlogPartnerSlot)
        {
            RememberBlogPair(blog);
            changed = true;
        }

        ModelPair summarize = ClampPair(SummarizePrimarySlot, SummarizePartnerSlot);
        if (summarize.Primary != SummarizePrimarySlot || summarize.Partner != SummarizePartnerSlot)
        {
            RememberSummarizePair(summarize);
            changed = true;
        }

        CombineSlot = NormalizeSlot(CombineSlot);

        if (RetiredAnthropicModels.Contains(ModelAId.Trim()) && ModelAProvider == AiProvider.Anthropic)
        {
            ModelAId = DefaultAnthropicModel;
            changed = true;
        }

        if (RetiredAnthropicModels.Contains(ModelBId.Trim()) && ModelBProvider == AiProvider.Anthropic)
        {
            ModelBId = DefaultAnthropicModel;
            changed = true;
        }

        if (RetiredAnthropicModels.Contains((ModelCId ?? string.Empty).Trim()) && ModelCProvider == AiProvider.Anthropic)
        {
            ModelCId = DefaultAnthropicModel;
            changed = true;
        }

        if (RetiredAnthropicModels.Contains((AnthropicModel ?? string.Empty).Trim()))
        {
            AnthropicModel = DefaultAnthropicModel;
            changed = true;
        }

        if (changed)
        {
            try { Save(); } catch { /* best effort */ }
        }
    }

    internal void PersistConnectionsIfNeeded(string originalJson)
    {
        if (originalJson.Contains("\"ModelAConnectionId\"", StringComparison.Ordinal) &&
            originalJson.Contains("\"Connections\"", StringComparison.Ordinal))
        {
            return;
        }

        if (!TryBackupPreProviders())
        {
            return;
        }

        try { Save(); } catch { /* best effort; in-memory connections still work */ }
    }

    internal static bool TryBackupPreProviders()
    {
        string dest = Path.Combine(SettingsDirectory, "settings.pre-providers.json");
        if (File.Exists(dest))
        {
            return true;
        }

        if (!File.Exists(SettingsPath))
        {
            return true;
        }

        try
        {
            File.Copy(SettingsPath, dest, overwrite: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Save()
    {
        EnsureConnections();
        SyncLegacyProviderFieldsFromConnections();

        if (File.Exists(SettingsPath) &&
            !FileContainsConnectionFormat(SettingsPath) &&
            !TryBackupPreProviders())
        {
            throw new InvalidOperationException(
                "Folio could not copy settings.json to settings.pre-providers.json, so it did not write the new settings format.");
        }

        // Keep legacy fields in sync so older code paths / Combine hints stay coherent.
        AiProvider = ModelAProvider;
        if (ModelAProvider == AiProvider.Anthropic)
        {
            AnthropicModel = ModelAId;
        }
        else
        {
            OpenAiModel = ModelAId;
        }

        if (ModelBProvider == AiProvider.Anthropic)
        {
            AnthropicModel = string.IsNullOrWhiteSpace(AnthropicModel) ? ModelBId : AnthropicModel;
        }
        else if (ModelBProvider == AiProvider.OpenAi && ModelAProvider != AiProvider.OpenAi)
        {
            OpenAiModel = ModelBId;
        }

        if (ModelCEnabled && ModelCProvider == AiProvider.Anthropic && ModelAProvider != AiProvider.Anthropic && ModelBProvider != AiProvider.Anthropic)
        {
            AnthropicModel = string.IsNullOrWhiteSpace(AnthropicModel) ? ModelCId : AnthropicModel;
        }
        else if (ModelCEnabled && ModelCProvider == AiProvider.OpenAi && ModelAProvider != AiProvider.OpenAi && ModelBProvider != AiProvider.OpenAi)
        {
            OpenAiModel = ModelCId;
        }

        lock (IoGate)
        {
            if (_blockOverwrite && File.Exists(SettingsPath) && !TryReadSettings(SettingsPath, out _))
            {
                throw new InvalidOperationException(
                    "Folio will not overwrite settings.json because it could not be read. " +
                    "The unreadable file was left in place so saved keys stay recoverable.");
            }

            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            WriteAtomically(json, keepBackup: true);
            _blockOverwrite = false;
        }
    }

    private static void WriteAtomically(string json, bool keepBackup)
    {
        Directory.CreateDirectory(SettingsDirectory);
        string tmp = SettingsTempPath;
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(json);
            writer.Flush();
            stream.Flush(true);
        }

        if (File.Exists(SettingsPath))
        {
            string? backup = keepBackup ? SettingsBackupPath : null;
            File.Replace(tmp, SettingsPath, backup, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tmp, SettingsPath);
        }
    }

    private void SyncLegacyProviderFieldsFromConnections()
    {
        SyncSlotProvider(ModelSlot.A, ConnectionOf(ModelSlot.A), kind => ModelAProvider = kind);
        SyncSlotProvider(ModelSlot.B, ConnectionOf(ModelSlot.B), kind => ModelBProvider = kind);
        SyncSlotProvider(ModelSlot.C, ConnectionOf(ModelSlot.C), kind => ModelCProvider = kind);

        CopyLegacyModel(ModelSlot.A);
        CopyLegacyModel(ModelSlot.B);
        if (ModelCEnabled)
        {
            CopyLegacyModel(ModelSlot.C);
        }
    }

    private static void SyncSlotProvider(ModelSlot slot, AiConnection connection, Action<AiProvider> setProvider)
    {
        if (connection.Kind == AiConnectionKind.OpenAi)
        {
            setProvider(AiProvider.OpenAi);
        }
        else if (connection.Kind == AiConnectionKind.Anthropic)
        {
            setProvider(AiProvider.Anthropic);
        }
    }

    private void CopyLegacyModel(ModelSlot slot)
    {
        AiConnection connection = ConnectionOf(slot);
        string modelId = ModelIdOf(slot);
        if (connection.Kind == AiConnectionKind.Anthropic &&
            string.Equals(connection.Id, AiConnection.AnthropicId, StringComparison.OrdinalIgnoreCase))
        {
            AnthropicModel = modelId;
        }
        else if (connection.Kind == AiConnectionKind.OpenAi &&
                 string.Equals(connection.Id, AiConnection.OpenAiId, StringComparison.OrdinalIgnoreCase))
        {
            OpenAiModel = modelId;
        }
    }

    private static string ReadAllTextShared(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or FileNotFoundException && attempt < 8)
            {
                Thread.Sleep(25 * attempt);
            }
        }
    }

    private static bool FileContainsConnectionFormat(string path)
    {
        try
        {
            string json = ReadAllTextShared(path);
            return json.Contains("\"ModelAConnectionId\"", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
