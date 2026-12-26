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

    public ModelSlot ResearchPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot ResearchPartnerSlot { get; set; } = ModelSlot.B;
    public ModelSlot RedTeamPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot RedTeamPartnerSlot { get; set; } = ModelSlot.B;
    public ModelSlot BlogPrimarySlot { get; set; } = ModelSlot.A;
    public ModelSlot BlogPartnerSlot { get; set; } = ModelSlot.B;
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

    /// <summary>Optional full path to ocrmypdf(.exe). Empty = look on PATH and in Python Scripts folders.</summary>
    public string OcrmypdfPath { get; set; } = string.Empty;

    /// <summary>"auto" (default: Folio judges the engine and settings per PDF), "ocrmypdf" (Tesseract), "marker" (Marker/Surya), or "ollama" (local vision model); the last two fall back to OCRmyPDF.</summary>
    public string OcrEngine { get; set; } = "auto";

    /// <summary>Optional full path to marker_single(.exe). Empty = look on PATH and in Python Scripts folders.</summary>
    public string MarkerPath { get; set; } = string.Empty;

    /// <summary>Tesseract language codes joined with '+', e.g. "nld+eng".</summary>
    /// <summary>Ollama server used for vision-model OCR.</summary>
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    /// <summary>Vision model (must be pulled in Ollama) used for OCR, for example qwen2.5vl:7b.</summary>
    public string OllamaVisionModel { get; set; } = "qwen2.5vl:7b";
    /// <summary>With the Ollama vision engine, crop figures out of scanned pages and link them in the Markdown.</summary>
    public bool OcrExtractFigures { get; set; } = true;
    public string OcrLanguages { get; set; } = "nld+eng";

    /// <summary>Optional folder with tessdata_best language files (sets TESSDATA_PREFIX for OCR runs).</summary>
    public string OcrTessdataPath { get; set; } = string.Empty;

    public int ClampMaxInputCharacters() =>
        Math.Clamp(MaxInputCharacters <= 0 ? 200_000 : MaxInputCharacters, 10_000, 2_000_000);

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

    public int ClampMaxOutputContinuations() =>
        Math.Clamp(MaxOutputContinuations < 0 ? 4 : MaxOutputContinuations, 0, 20);

    // ---- Legacy fields (still deserialized for migration) ----
    public AiProvider AiProvider { get; set; } = AiProvider.Anthropic;
    public string AnthropicModel { get; set; } = DefaultAnthropicModel;
    public string OpenAiModel { get; set; } = DefaultOpenAiModel;

    [JsonIgnore]
    public string ModelADisplay => $"{ModelAProvider} / {ResolveModelId(ModelAProvider, ModelAId)}";

    [JsonIgnore]
    public string ModelBDisplay => $"{ModelBProvider} / {ResolveModelId(ModelBProvider, ModelBId)}";

    [JsonIgnore]
    public string ModelCDisplay => $"{ModelCProvider} / {ResolveModelId(ModelCProvider, ModelCId)}";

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

    /// <summary>True when at least two configured slots have API keys, so a dual-model round can start.</summary>
    public bool CanRedTeam() => UsableSlots().Count >= 2;

    public bool CanUseSlot(ModelSlot slot) =>
        IsSlotConfigured(slot) && HasApiKey(ProviderOf(slot));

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

    public AiProvider ProviderOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBProvider,
        ModelSlot.C => ModelCProvider,
        _ => ModelAProvider,
    };

    public string ModelIdOf(ModelSlot slot) => NormalizeSlot(slot) switch
    {
        ModelSlot.B => ModelBId,
        ModelSlot.C => ModelCId,
        _ => ModelAId,
    };

    public string DisplayOf(ModelSlot slot)
    {
        ModelSlot resolved = NormalizeSlot(slot);
        return $"{resolved.Letter()} / {ProviderOf(resolved)} / {ResolveModelId(ProviderOf(resolved), ModelIdOf(resolved))}";
    }

    public string RoleDisplay(ModelSlot slot) =>
        $"{NormalizeSlot(slot).Letter()} ({ProviderOf(slot)} / {ResolveModelId(ProviderOf(slot), ModelIdOf(slot))})";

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

    public void SetTavilyApiKey(string plaintext) =>
        TavilyApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);

    public void SetBraveApiKey(string plaintext) =>
        BraveApiKeyProtected = SecretStore.Protect(plaintext?.Trim() ?? string.Empty);

    public bool HasTavilyKey() => !string.IsNullOrWhiteSpace(GetTavilyApiKey());

    public bool HasBraveKey() => !string.IsNullOrWhiteSpace(GetBraveApiKey());

    /// <summary>
    /// Web search is always available: without Tavily/Brave keys (or when they fail) Folio
    /// falls back to keyless DuckDuckGo and Wikipedia. Use HasTavilyKey/HasBraveKey to ask about keys.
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
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Folio");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static AppSettings Load()
    {
        LegacyDataMigrator.MigrateIfNeeded();

        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Migrate();
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Migrate()
    {
        bool changed = false;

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

    public void Save()
    {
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

        Directory.CreateDirectory(SettingsDirectory);
        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }
}
