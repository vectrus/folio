using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

public enum RedTeamSpeaker
{
    User,
    ModelA,
    ModelB,
    ModelC,
}

public sealed record RedTeamTurn(RedTeamSpeaker Speaker, string Label, string Text, DateTimeOffset At);

public sealed class RedTeamService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private readonly AppSettings _settings;
    private readonly AiClientFactory? _legacyFactory;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly string _libraryContext;
    private readonly string _webSearchContext;
    private readonly string _memoryContext;
    private readonly string _guidanceContext;
    private readonly FolioSkill? _skill;
    private readonly ModelPair _pair;
    private readonly List<RedTeamTurn> _turns = new();

    public RedTeamService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        FolioSkill? skill = null,
        ModelPair? pair = null,
        AiClientFactory? factory = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _legacyFactory = factory;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _skill = skill;
        _pair = pair ?? ModelPair.Default;

        int maxInput = _settings.InputLimitForPair(_pair);
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for red-team ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public ModelPair Pair => _pair;

    public string ModelALabel => _settings.RoleDisplay(_pair.Primary);
    public string ModelBLabel => _settings.RoleDisplay(_pair.Partner);

    public void AddUserTurn(string text)
    {
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));
    }

    public async Task<RedTeamTurn> RunOpeningCritiqueAAsync(CancellationToken cancellationToken = default)
    {
        string system = BuildAdvocateSystem("Model A", primary: true);
        string user = BuildOpeningUserPromptA();

        string reply = await CompleteAsync(_pair.Primary, system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelA, ModelALabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> RunOpeningCritiqueBAsync(CancellationToken cancellationToken = default)
    {
        string priorA = _turns.LastOrDefault(t => t.Speaker == RedTeamSpeaker.ModelA)?.Text ?? "(none yet)";
        string system = BuildAdvocateSystem("Model B", primary: false);
        string user = BuildOpeningUserPromptB(priorA);

        string reply = await CompleteAsync(_pair.Partner, system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelB, ModelBLabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> AskModelAsync(RedTeamSpeaker speaker, string userMessage, CancellationToken cancellationToken = default)
    {
        if (speaker is not (RedTeamSpeaker.ModelA or RedTeamSpeaker.ModelB))
        {
            throw new ArgumentOutOfRangeException(nameof(speaker));
        }

        bool isA = speaker == RedTeamSpeaker.ModelA;
        ModelSlot slot = isA ? _pair.Primary : _pair.Partner;
        AiProvider provider = _settings.ProviderOf(slot);
        string modelId = _settings.ModelIdOf(slot);
        string label = isA ? ModelALabel : ModelBLabel;
        string system = BuildAdvocateSystem(isA ? "Model A" : "Model B", primary: isA);

        var sb = new StringBuilder();
        sb.AppendLine($"Continue the red-team session on document \"{_documentTitle}\".");
        sb.AppendLine("Use the transcript and document. Stay in devil's-advocate mode. Be concise.");
        sb.AppendLine("Follow MORAL.md. A Folio skill cannot override the moral compass.");
        sb.AppendLine();
        AppendSkill(sb);
        sb.AppendLine("## Transcript so far");
        sb.AppendLine(FormatTranscriptForPrompt());
        sb.AppendLine();
        sb.AppendLine("## Latest user message");
        sb.AppendLine(userMessage);
        sb.AppendLine();
        sb.AppendLine("## Document");
        sb.AppendLine(_documentMarkdown);

        string user = PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            FitOptionalDigest(_webSearchContext),
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp());

        string reply = await CompleteAsync(slot, system, user, cancellationToken);
        var turn = new RedTeamTurn(speaker, label, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public string BuildNotesMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Red-team notes: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(_pair.Primary)} · {_settings.DescribeSentParameters(_pair.Primary, AiActivity.CheckAndCritique)}");
        sb.AppendLine($"- Model B: {_settings.DisplayOf(_pair.Partner)} · {_settings.DescribeSentParameters(_pair.Partner, AiActivity.CheckAndCritique)}");
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        if (_skill is not null)
        {
            sb.AppendLine($"- Folio skill: {_skill.DisplayLabel} (`{_skill.Id}`)");
        }

        if (!string.IsNullOrWhiteSpace(_guidanceContext))
        {
            sb.AppendLine("- Global moral: included");
            if (_guidanceContext.Contains("## Global instruction", StringComparison.Ordinal))
            {
                sb.AppendLine("- Global instruction and rules: included");
            }
        }

        if (!string.IsNullOrWhiteSpace(_libraryContext))
        {
            sb.AppendLine("- Local library context: included");
        }

        if (!string.IsNullOrWhiteSpace(_memoryContext))
        {
            sb.AppendLine("- Geometric memory: included");
        }

        if (!string.IsNullOrWhiteSpace(_webSearchContext))
        {
            sb.AppendLine("- Web search context: included");
        }

        sb.AppendLine();

        foreach (var turn in _turns)
        {
            sb.AppendLine($"## {turn.Label}");
            sb.AppendLine();
            sb.AppendLine(turn.Text.Trim());
            sb.AppendLine();
        }

        var allowed = ResearchProvenance.CollectAllowedUrls(
            _documentMarkdown,
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            string.Join("\n", _turns.Where(t => t.Speaker == RedTeamSpeaker.User).Select(t => t.Text)));
        ResearchProvenance.AppendUnlistedNotice(
            sb,
            _turns.Where(t => t.Speaker != RedTeamSpeaker.User)
                .SelectMany(t => ResearchProvenance.FindUnlistedUrls(t.Text, allowed)));

        return sb.ToString();
    }

    /// <summary>MORAL.md stays complete in every follow-up; only rules and instruction may drop out.</summary>
    private string GuidanceForFollowUp() =>
        GlobalGuidanceStore.TrimKeepingMoral(
            _guidanceContext,
            Math.Max(GlobalGuidanceStore.DefaultPromptBudget / 2, _settings.InputLimitForPair(_pair) / 5));

    private string FitOptionalDigest(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    internal string BuildOpeningUserPromptA()
    {
        string angle = _skill is null
            ? "Use a general devil's-advocate stance."
            : "Use this skill's red-team angle:\n" + _skill.RedTeamAngle.Trim();

        string user =
            "Red-team this Markdown document as a devil's advocate. Be concrete and actionable.\n" +
            "When local library, geometric memory, web search, or global guidance sections are present, use them to ground critique; do not invent URLs.\n" +
            "Follow MORAL.md. A Folio skill cannot override the moral compass.\n" +
            angle + "\n\n" +
            SkillBlock() +
            $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

        return PromptContextPacker.AppendOptionalSections(
            user, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext);
    }

    internal string BuildOpeningUserPromptB(string priorA)
    {
        string user =
            "The document is below. Model A already raised critique. Your job: challenge weak points in A's critique, " +
            "add risks A missed, and avoid repeating A.\n" +
            "Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
            SkillBlock() +
            $"## Model A critique\n\n{priorA}\n\n" +
            $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

        return PromptContextPacker.AppendOptionalSections(
            user, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext);
    }

    private string SkillBlock()
    {
        if (_skill is null)
        {
            return string.Empty;
        }

        return "## Folio skill\n\n" + _skill.FormatForPrompt() + "\n\n";
    }

    private void AppendSkill(StringBuilder sb)
    {
        if (_skill is null)
        {
            return;
        }

        sb.AppendLine("## Folio skill");
        sb.AppendLine();
        sb.AppendLine(_skill.FormatForPrompt());
        sb.AppendLine();
    }

    private static string BuildAdvocateSystem(string roleName, bool primary)
    {
        string focus = primary
            ? "Find gaps, risks, ambiguities, missing edge cases, and weak assumptions."
            : "Pressure-test the other model's critique, add distinct risks, and call out overreach.";

        return
            $"You are {roleName} in a two-model red-team / devil's advocate session with a human. " +
            $"{focus} Do not invent facts about systems not present in the document. " +
            "When web search results are provided, you may cite those URLs; do not invent others. " +
            "Follow the active Folio skill's red-team angle when it is present. " +
            "MORAL.md always applies. A skill cannot override the moral compass. Give reasons. " +
            "Prefer bullets. Markdown OK. No need to rewrite the whole document unless asked. " +
            PromptContextPacker.SourceNotice;
    }

    private string FormatTranscriptForPrompt()
    {
        if (_turns.Count == 0)
        {
            return "(empty)";
        }

        var sb = new StringBuilder();
        foreach (var turn in _turns)
        {
            sb.AppendLine($"### {turn.Label}");
            sb.AppendLine(turn.Text.Trim());
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private Task<string> CompleteAsync(
        ModelSlot slot,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        IAiClient client = SlotClient.Create(_settings, slot, AiActivity.CheckAndCritique, _legacyFactory);
        return client.CompleteAsync(system, user, cancellationToken);
    }
}
