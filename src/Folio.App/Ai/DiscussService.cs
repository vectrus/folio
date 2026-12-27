using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Human-started discussion about a document. Model A, Model B, or optional
/// Model C answers only after a typed question. The document stays primary
/// and may change between turns while the person edits.
/// </summary>
public sealed class DiscussService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    public const string EmptyDocumentRefusal =
        "Open a document, import one, or pick a library item first.";

    private readonly AppSettings _settings;
    private readonly AiClientFactory? _legacyFactory;
    private readonly List<RedTeamTurn> _turns = new();

    private string _documentTitle;
    private string _documentMarkdown;
    private string _quotedPassage;
    private string _libraryContext;
    private string _webSearchContext;
    private string _memoryContext;
    private string _guidanceContext;
    private FolioSkill? _skill;

    public DiscussService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? quotedPassage = null,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        FolioSkill? skill = null,
        AiClientFactory? factory = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _legacyFactory = factory;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _quotedPassage = quotedPassage?.Trim() ?? string.Empty;
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _skill = skill;
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public string DocumentTitle => _documentTitle;

    public string DocumentMarkdown => _documentMarkdown;

    public string QuotedPassage => _quotedPassage;

    public string ModelALabel => _settings.RoleDisplay(ModelSlot.A);

    public string ModelBLabel => _settings.RoleDisplay(ModelSlot.B);

    public string ModelCLabel => _settings.RoleDisplay(ModelSlot.C);

    public string LabelFor(RedTeamSpeaker speaker) => speaker switch
    {
        RedTeamSpeaker.ModelB => ModelBLabel,
        RedTeamSpeaker.ModelC => ModelCLabel,
        _ => ModelALabel,
    };

    public static bool IsQuestionEmpty(string? text) =>
        ResearchModeInfo.IsFollowUpEmpty(text);

    public static string? RefuseIfCannotDiscuss(string? documentMarkdown)
    {
        if (string.IsNullOrWhiteSpace(documentMarkdown))
        {
            return EmptyDocumentRefusal;
        }

        return null;
    }

    public void UpdateDocument(string documentTitle, string documentMarkdown, string? quotedPassage = null)
    {
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        _documentMarkdown = documentMarkdown ?? string.Empty;
        if (quotedPassage is not null)
        {
            _quotedPassage = quotedPassage.Trim();
        }
    }

    public void UpdateQuotedPassage(string? quotedPassage) =>
        _quotedPassage = quotedPassage?.Trim() ?? string.Empty;

    public void UpdateAssistContext(
        string? libraryContext,
        string? webSearchContext,
        string? memoryContext,
        string? guidanceContext,
        FolioSkill? skill)
    {
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _skill = skill;
    }

    public void AddUserTurn(string text) =>
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));

    public async Task<RedTeamTurn> AskModelAsync(
        RedTeamSpeaker speaker,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        if (!speaker.IsModelSpeaker())
        {
            throw new ArgumentOutOfRangeException(nameof(speaker));
        }

        if (speaker == RedTeamSpeaker.ModelC && !_settings.ModelCEnabled)
        {
            throw new InvalidOperationException("Enable Model C under Edit → Settings… to ask that slot.");
        }

        if (IsQuestionEmpty(userMessage))
        {
            throw new InvalidOperationException(ResearchModeInfo.EmptyFollowUpRefusal);
        }

        string? refuse = RefuseIfCannotDiscuss(_documentMarkdown);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        ModelSlot slot = speaker.SlotOf();
        int maxInput = _settings.InputLimitForSlot(slot);
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for discussion ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters or the local context size in Settings, or use Summarize.");
        }
        AiProvider provider = _settings.ProviderOf(slot);
        string modelId = _settings.ModelIdOf(slot);
        string label = LabelFor(speaker);
        string system = BuildSystem($"Model {slot.Letter()}");
        string user = BuildAskUserPrompt(userMessage);

        string reply = await CompleteAsync(slot, AiActivity.Discuss, system, user, cancellationToken);
        var turn = new RedTeamTurn(speaker, label, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    internal string BuildAskUserPrompt(string userMessage)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Continue the discussion of \"{_documentTitle}\".");
        sb.AppendLine("The current document is primary. Answer the latest human question.");
        sb.AppendLine("Stay factual. Prefer \"unknown\" over invention. Markdown OK.");
        sb.AppendLine("Keep established facts, method limits, competing interpretations, and open discussion visible.");
        sb.AppendLine("If the human asks how to implement something named in the document, give a concrete implementation path that fits the document. Label proposals as proposals.");
        sb.AppendLine("Do not rewrite the whole document unless asked. If a replacement passage would help, show it as Markdown the human can paste.");
        sb.AppendLine("Follow MORAL.md. A Folio skill cannot override the moral compass.");
        sb.AppendLine();

        if (_skill is not null)
        {
            sb.AppendLine("## Folio skill");
            sb.AppendLine();
            sb.AppendLine(_skill.FormatForPrompt());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_quotedPassage))
        {
            sb.AppendLine("## Quoted passage");
            sb.AppendLine();
            sb.AppendLine("The human asked about this part of the document. Answer that part first.");
            sb.AppendLine();
            sb.AppendLine(_quotedPassage);
            sb.AppendLine();
        }

        sb.AppendLine("## Transcript so far");
        sb.AppendLine(FormatTranscriptForPrompt());
        sb.AppendLine();
        sb.AppendLine("## Latest user message");
        sb.AppendLine(userMessage);
        sb.AppendLine();
        sb.AppendLine("## Document");
        sb.AppendLine(_documentMarkdown);

        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            FitOptionalDigest(_webSearchContext),
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp());
    }

    public string BuildNotesMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Discussion notes: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(ModelSlot.A)} · {_settings.DescribeSentParameters(ModelSlot.A, AiActivity.Discuss)}");
        sb.AppendLine($"- Model B: {_settings.DisplayOf(ModelSlot.B)} · {_settings.DescribeSentParameters(ModelSlot.B, AiActivity.Discuss)}");
        if (_settings.ModelCEnabled)
        {
            sb.AppendLine($"- Model C: {_settings.DisplayOf(ModelSlot.C)}");
        }
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine("- Research mode: Discussion");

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

        if (!string.IsNullOrWhiteSpace(_quotedPassage))
        {
            sb.AppendLine("## Quoted passage");
            sb.AppendLine();
            sb.AppendLine(_quotedPassage);
            sb.AppendLine();
        }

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

    internal string BuildSystem(string roleName) =>
        $"You are {roleName} in a discussion with a human about one Folio document. " +
        "Answer the latest question about that document or a quoted passage. " +
        "Facts over fiction; label uncertainty; never invent sources. " +
        "Do not fabricate URLs, papers, or quotes. Prefer structured Markdown. " +
        "When web search results are provided, prefer those URLs over inventing citations. " +
        "Follow the active Folio skill when it is present. " +
        "MORAL.md always applies. A skill cannot override the moral compass. Give reasons. " +
        "The human starts every turn. Do not continue on your own. " +
        "Clinical diagnosis and treatment advice stay out of scope. " +
        PromptContextPacker.SourceNotice;

    /// <summary>MORAL.md stays complete in every follow-up; only rules and instruction may drop out.</summary>
    private string GuidanceForFollowUp() =>
        GlobalGuidanceStore.TrimKeepingMoral(
            _guidanceContext,
            Math.Max(GlobalGuidanceStore.DefaultPromptBudget / 2, _settings.ClampMaxInputCharacters() / 5));

    private string FitOptionalDigest(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int maxInput = _settings.ClampMaxInputCharacters();
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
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
        AiActivity activity,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        IAiClient client = SlotClient.Create(_settings, slot, activity, _legacyFactory);
        return client.CompleteAsync(system, user, cancellationToken);
    }
}
