using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Picks a stored Folio skill or asks Model A to write one when nothing fits.
/// Generation always includes MORAL.md. Models do not start until a person asks.
/// </summary>
public sealed class FolioSkillService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private readonly AppSettings _settings;
    private readonly FolioSkillStore _store;
    private readonly AiClientFactory? _legacyFactory;

    public FolioSkillService(
        AppSettings settings,
        FolioSkillStore? store = null,
        AiClientFactory? factory = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _store = store ?? FolioSkillStore.FromSettings(settings);
        _legacyFactory = factory;
    }

    public FolioSkillStore Store => _store;

    public FolioSkillRouteResult Preview(
        string documentTitle,
        string documentMarkdown,
        IReadOnlyList<string>? extraTerms = null)
    {
        _store.EnsureDefaults();
        return FolioSkillRouter.Match(_store.List(), documentTitle, documentMarkdown, extraTerms);
    }

    public async Task<FolioSkill> EnsureSkillAsync(
        string documentTitle,
        string documentMarkdown,
        FolioSkill? userSelected = null,
        IReadOnlyList<string>? extraTerms = null,
        CancellationToken cancellationToken = default,
        ModelSlot writer = ModelSlot.A)
    {
        if (userSelected is not null)
        {
            FolioSkillGuardResult chosen = FolioSkillGuard.Apply(userSelected);
            return chosen.Rewritten ? chosen.Skill : _store.Save(userSelected);
        }

        FolioSkillRouteResult preview = Preview(documentTitle, documentMarkdown, extraTerms);
        if (preview.StrongMatch && preview.MatchedSkill is not null)
        {
            return FolioSkillGuard.Apply(preview.MatchedSkill).Skill;
        }

        return await GenerateAsync(documentTitle, documentMarkdown, extraTerms, cancellationToken, writer);
    }

    public async Task<FolioSkill> GenerateAsync(
        string documentTitle,
        string documentMarkdown,
        IReadOnlyList<string>? extraTerms = null,
        CancellationToken cancellationToken = default,
        ModelSlot writer = ModelSlot.A)
    {
        _store.EnsureDefaults();
        string moral = LoadMoral(_settings);
        string head = documentMarkdown ?? string.Empty;
        if (head.Length > FolioSkillRouter.DocumentHeadChars)
        {
            head = head[..FolioSkillRouter.DocumentHeadChars];
        }

        string extra = extraTerms is { Count: > 0 }
            ? string.Join(", ", extraTerms)
            : "(none)";

        string system =
            "You write a Folio skill as Markdown for later research and red-team. " +
            "A Folio skill is a method for one subject. It is not a Guidance company pack. " +
            "MORAL.md always remains in force. Never tell a later model to ignore the moral compass. " +
            "Do not treat people as means. Do not propose dark patterns, hidden scoring of people, or collecting personal data. " +
            "Separate facts from interpretation. Keep open discussion alive. Return only the skill Markdown. " +
            PromptContextPacker.SourceNotice;

        string user =
            "Write one Folio skill for the document subject below.\n" +
            "Use this exact shape:\n" +
            "---\n" +
            "id: short-slug\n" +
            "title: Short title\n" +
            "subjects: comma, separated, terms\n" +
            "origin: generated\n" +
            "---\n\n" +
            "# Title\n\n" +
            "## When to use\n\n" +
            "## Evidence standard\n\n" +
            "## Method\n\n" +
            "## Open discussion\n\n" +
            "## Prompt\n\n" +
            "## Red-team angle\n\n" +
            "The skill must say that MORAL.md cannot be overridden.\n" +
            "Evidence standard must say what counts as a fact in this subject.\n" +
            "Open discussion must keep rival readings and unanswered questions.\n\n" +
            "## Global moral (always on)\n\n" +
            moral + "\n\n" +
            $"## Document title\n\n{documentTitle}\n\n" +
            $"## Document head\n\n{head}\n\n" +
            $"## Nearby memory terms\n\n{extra}\n";

        ModelSlot slot = _settings.CanUseSlot(writer)
            ? writer
            : _settings.UsableSlots().FirstOrDefault();
        IAiClient client = SlotClient.Create(_settings, slot, AiActivity.SummarizeAndCombine, _legacyFactory);
        string reply = await client.CompleteAsync(system, user, cancellationToken);
        FolioSkill parsed = FolioSkillStore.Parse(reply, FallbackIdFromTitle(documentTitle));
        parsed = parsed with { Origin = FolioSkillOrigin.Generated };
        FolioSkillGuardResult guarded = FolioSkillGuard.Apply(parsed);
        return _store.Save(guarded.Skill);
    }

    public static string LoadMoral(AppSettings? settings = null)
    {
        try
        {
            var guidance = GlobalGuidanceStore.FromSettings(settings);
            guidance.EnsureDefaults();
            string moral = guidance.Load().Moral;
            return string.IsNullOrWhiteSpace(moral) ? GlobalGuidanceDefaults.Moral : moral;
        }
        catch
        {
            return GlobalGuidanceDefaults.Moral;
        }
    }

    public static string LoadMoralPrompt(AppSettings? settings = null, int maxCharacters = GlobalGuidanceStore.DefaultPromptBudget)
    {
        try
        {
            return GlobalGuidanceStore.FromSettings(settings).LoadMoralPromptMarkdown(maxCharacters);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // The file is locked or gone. The shipped text applies until it can be read again.
            return GlobalGuidanceDefaults.Moral;
        }
    }

    private static string FallbackIdFromTitle(string? title)
    {
        string slug = FolioSkillStore.SanitizeId(title ?? "generated-skill");
        return string.IsNullOrWhiteSpace(slug) ? "generated-skill" : slug;
    }
}
