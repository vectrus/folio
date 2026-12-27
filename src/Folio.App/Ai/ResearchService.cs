using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Honest research session on a document's subject: facts over fiction,
/// open questions with best-effort answers. Uses Model A then Model B,
/// then optional user follow-ups (same dual-slot pattern as red-team).
/// Also hosts named innovation modes that reuse the same human-start loop.
/// </summary>
public sealed class ResearchService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private string _libraryContext;
    private string _webSearchContext;
    private string _memoryContext;
    private readonly string _guidanceContext;
    private string _sessionSourcesContext;
    private string _furtherReadingContext;
    private string _localCheckInstruction;
    private readonly FolioSkill? _skill;
    private readonly ResearchMode _mode;
    private readonly string _constraintBrief;
    private readonly string _attachedNotes;
    private bool _memoryWasEmpty;
    private readonly IReadOnlyList<string> _sourceItemIds;
    private readonly AiClientFactory? _legacyFactory;
    private readonly ModelPair _pair;
    private readonly List<RedTeamTurn> _turns = new();
    private readonly string? _originId;
    private string? _humanEditedA;
    private string? _humanEditedB;

    public ResearchService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        FolioSkill? skill = null,
        ResearchMode mode = ResearchMode.Research,
        string? constraintBrief = null,
        string? attachedNotes = null,
        bool memoryWasEmpty = false,
        IReadOnlyList<string>? sourceItemIds = null,
        AiClientFactory? factory = null,
        ModelPair? pair = null,
        string? sessionSourcesContext = null,
        string? furtherReadingContext = null,
        string? localCheckInstruction = null,
        string? originId = null)
    {
        _originId = originId;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _pair = pair ?? ModelPair.Default;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _skill = skill;
        _mode = mode;
        _constraintBrief = constraintBrief?.Trim() ?? string.Empty;
        _attachedNotes = attachedNotes?.Trim() ?? string.Empty;
        _sessionSourcesContext = sessionSourcesContext?.Trim() ?? string.Empty;
        _furtherReadingContext = furtherReadingContext?.Trim() ?? string.Empty;
        _localCheckInstruction = localCheckInstruction?.Trim() ?? string.Empty;
        _memoryWasEmpty = memoryWasEmpty || string.IsNullOrWhiteSpace(_memoryContext);
        _sourceItemIds = sourceItemIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
            ?? (IReadOnlyList<string>)Array.Empty<string>();
        _legacyFactory = factory;

        string? refuse = RefuseIfCannotStart(_mode, _documentMarkdown, _constraintBrief);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for research ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public ResearchMode Mode => _mode;

    public ModelPair Pair => _pair;

    public string ModelALabel => _settings.RoleDisplay(_pair.Primary);
    public string ModelBLabel => _settings.RoleDisplay(_pair.Partner);

    public bool OpeningRoundComplete =>
        _turns.Any(t => t.Speaker == RedTeamSpeaker.ModelA)
        && _turns.Any(t => t.Speaker == RedTeamSpeaker.ModelB);

    public static string? RefuseIfCannotStart(ResearchMode mode, string? documentMarkdown, string? constraintBrief)
    {
        if (mode != ResearchMode.Synthesis)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(documentMarkdown) && string.IsNullOrWhiteSpace(constraintBrief))
        {
            return "Synthesis needs a document or a human brief.";
        }

        return null;
    }

    public void AddUserTurn(string text) =>
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));

    public void RestorePriorNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes) || _turns.Count > 0)
        {
            return;
        }

        RecordTurn(new RedTeamTurn(
            RedTeamSpeaker.ModelA,
            "Prior research",
            notes.Trim(),
            DateTimeOffset.Now));
        RecordTurn(new RedTeamTurn(
            RedTeamSpeaker.ModelB,
            "Prior verification",
            "Prior research notes restored. Ask a follow-up to continue, or start a new round to expand.",
            DateTimeOffset.Now));
    }

    public string WorkingResultText(RedTeamSpeaker speaker) => speaker switch
    {
        RedTeamSpeaker.ModelA => _humanEditedA ?? CombineSpeakerTurns(RedTeamSpeaker.ModelA),
        RedTeamSpeaker.ModelB => _humanEditedB ?? CombineSpeakerTurns(RedTeamSpeaker.ModelB),
        _ => string.Empty,
    };

    public void ApplyHumanResultEdits(string? modelAText, string? modelBText)
    {
        if (modelAText is not null)
        {
            _humanEditedA = modelAText;
        }

        if (modelBText is not null)
        {
            _humanEditedB = modelBText;
        }
    }

    public void UpdateAssistContext(
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? sessionSourcesContext = null,
        string? furtherReadingContext = null,
        string? localCheckInstruction = null)
    {
        if (localCheckInstruction is not null)
        {
            _localCheckInstruction = localCheckInstruction.Trim();
        }

        if (libraryContext is not null)
        {
            _libraryContext = libraryContext.Trim();
        }

        if (webSearchContext is not null)
        {
            _webSearchContext = webSearchContext.Trim();
        }

        if (memoryContext is not null)
        {
            _memoryContext = memoryContext.Trim();
            _memoryWasEmpty = string.IsNullOrWhiteSpace(_memoryContext);
        }

        if (sessionSourcesContext is not null)
        {
            _sessionSourcesContext = sessionSourcesContext.Trim();
        }

        if (furtherReadingContext is not null)
        {
            _furtherReadingContext = furtherReadingContext.Trim();
        }
    }

    public async Task<RedTeamTurn> RunPrimaryResearchAsync(CancellationToken cancellationToken = default)
    {
        string system = BuildResearchSystem("Model A", verifier: false);
        string user = BuildPrimaryUserPrompt();

        string reply = await CompleteAsync(_pair.Primary, PrimaryActivity(), system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelA, ModelALabel, reply, DateTimeOffset.Now);
        RecordTurn(turn);
        return turn;
    }

    public async Task<RedTeamTurn> RunVerificationPassAsync(CancellationToken cancellationToken = default)
    {
        string priorA = WorkingResultText(RedTeamSpeaker.ModelA);
        if (string.IsNullOrWhiteSpace(priorA))
        {
            priorA = "(none yet)";
        }
        string system = BuildResearchSystem("Model B", verifier: true);
        string user = BuildVerificationUserPrompt(priorA);

        string reply = await CompleteAsync(_pair.Partner, AiActivity.CheckAndCritique, system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelB, ModelBLabel, reply, DateTimeOffset.Now);
        RecordTurn(turn);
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
        string system = BuildResearchSystem(isA ? "Model A" : "Model B", verifier: !isA);

        var sb = new StringBuilder();
        sb.AppendLine($"Continue the {ResearchModeInfo.DisplayName(_mode)} session on \"{_documentTitle}\".");
        sb.AppendLine("Stay factual. Prefer \"unknown\" over invention. Markdown OK.");
        sb.AppendLine("Keep established facts, method limits, competing interpretations, and open discussion visible.");
        sb.AppendLine("Use attached session sources, geometric memory, and further-reading links. If a referenced book is in those sections, use that text.");
        sb.AppendLine("Follow MORAL.md. A Folio skill cannot override the moral compass.");
        if (_mode == ResearchMode.HypothesisSheet)
        {
            sb.AppendLine("The human may keep, kill, or rewrite a hypothesis. Label every hypothesis as a hypothesis.");
        }

        if (_localCheckInstruction.Length > 0)
        {
            sb.AppendLine(_localCheckInstruction);
        }

        sb.AppendLine();
        AppendSkill(sb);
        AppendBriefAndNotes(sb);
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
            GuidanceForFollowUp(),
            FitSessionSources(_sessionSourcesContext),
            FitOptionalDigest(_furtherReadingContext));

        string reply = await CompleteAsync(slot, isA ? PrimaryActivity() : AiActivity.CheckAndCritique, system, user, cancellationToken);
        var turn = new RedTeamTurn(speaker, label, reply, DateTimeOffset.Now);
        RecordTurn(turn);
        return turn;
    }

    public string BuildNotesMarkdown()
    {
        var allowed = ResearchProvenance.CollectAllowedUrls(
            _documentMarkdown,
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _attachedNotes,
            _constraintBrief,
            _sessionSourcesContext,
            _furtherReadingContext);

        var sb = new StringBuilder();
        sb.AppendLine(ResearchModeInfo.NotesHeading(_mode, _documentTitle));
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(_pair.Primary)} · {_settings.DescribeSentParameters(_pair.Primary, PrimaryActivity())}");
        sb.AppendLine($"- Model B: {_settings.DisplayOf(_pair.Partner)} · {_settings.DescribeSentParameters(_pair.Partner, AiActivity.CheckAndCritique)}");
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        if (_originId is not null)
        {
            sb.AppendLine(ResearchOriginStore.FormatLine(_originId));
        }

        if (_mode != ResearchMode.Research)
        {
            sb.AppendLine($"- Research mode: {ResearchModeInfo.DisplayName(_mode)}");
        }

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
        else if (_mode == ResearchMode.Transfer)
        {
            sb.AppendLine("- Geometric memory: empty or not included");
        }

        if (!string.IsNullOrWhiteSpace(_webSearchContext))
        {
            sb.AppendLine("- Web search context: included");
        }

        if (!string.IsNullOrWhiteSpace(_sessionSourcesContext))
        {
            sb.AppendLine("- Session sources: included");
        }

        if (!string.IsNullOrWhiteSpace(_furtherReadingContext))
        {
            sb.AppendLine("- Further reading: included");
        }

        if (_sourceItemIds.Count > 0)
        {
            sb.AppendLine("- Source item ids: " + string.Join(", ", _sourceItemIds.Select(id => $"`{id}`")));
        }

        if (_mode == ResearchMode.Synthesis)
        {
            sb.AppendLine("- Status: draft proposal, not a finished decision");
        }

        sb.AppendLine();

        var omitted = new List<string>();
        var unlistedUrls = new List<string>();
        for (int i = 0; i < _turns.Count; i++)
        {
            if (!TryGetTurnTextForOutput(i, out string heading, out string text))
            {
                continue;
            }

            if (_mode == ResearchMode.PriorArt)
            {
                text = ResearchProvenance.RedactUnlistedUrls(text, allowed, out var unlisted);
                omitted.AddRange(unlisted);
            }

            else
            {
                unlistedUrls.AddRange(ResearchProvenance.FindUnlistedUrls(text, allowed));
            }

            sb.AppendLine($"## {heading}");
            sb.AppendLine();
            sb.AppendLine(text);
            sb.AppendLine();
        }

        ResearchProvenance.AppendUnlistedNotice(sb, unlistedUrls);

        if (_mode == ResearchMode.PriorArt && omitted.Count > 0)
        {
            sb.AppendLine("## Provenance check");
            sb.AppendLine();
            sb.AppendLine("These URLs were omitted because they were not in the document, library, geometric memory, attached notes, or provided web snippets:");
            foreach (string url in omitted.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine($"- `{url}`");
            }

            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_furtherReadingContext))
        {
            sb.AppendLine("## Further reading");
            sb.AppendLine();
            sb.AppendLine(_furtherReadingContext);
            sb.AppendLine();
        }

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
        // Keep follow-up digests short so transcript + document still fit.
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    private string FitSessionSources(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        int budget = Math.Min(40_000, Math.Max(8_000, maxInput / 3));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    internal string BuildPrimaryUserPrompt()
    {
        string user = _mode switch
        {
            ResearchMode.GapMap => BuildGapMapPrimaryPrompt(),
            ResearchMode.PriorArt => BuildPriorArtPrimaryPrompt(),
            ResearchMode.ContradictionHunt => BuildContradictionPrimaryPrompt(),
            ResearchMode.Transfer => BuildTransferPrimaryPrompt(),
            ResearchMode.HypothesisSheet => BuildHypothesisPrimaryPrompt(),
            ResearchMode.Synthesis => BuildSynthesisPrimaryPrompt(),
            _ => BuildResearchPrimaryPrompt(),
        };

        return PromptContextPacker.AppendOptionalSections(
            LocalCheckBlock() + user, _libraryContext, _webSearchContext, MemorySection(), _guidanceContext,
            _sessionSourcesContext, _furtherReadingContext);
    }

    internal string BuildVerificationUserPrompt(string priorA)
    {
        string user = _mode switch
        {
            ResearchMode.GapMap => BuildGapMapVerificationPrompt(priorA),
            ResearchMode.PriorArt => BuildPriorArtVerificationPrompt(priorA),
            ResearchMode.ContradictionHunt => BuildContradictionVerificationPrompt(priorA),
            ResearchMode.Transfer => BuildTransferVerificationPrompt(priorA),
            ResearchMode.HypothesisSheet => BuildHypothesisVerificationPrompt(priorA),
            ResearchMode.Synthesis => BuildSynthesisVerificationPrompt(priorA),
            _ => BuildResearchVerificationPrompt(priorA),
        };

        return PromptContextPacker.AppendOptionalSections(
            LocalCheckBlock() + user, _libraryContext, _webSearchContext, MemorySection(), _guidanceContext,
            _sessionSourcesContext, _furtherReadingContext);
    }

    private string LocalCheckBlock() =>
        _localCheckInstruction.Length == 0 ? string.Empty : _localCheckInstruction + "\n\n";

    private string BuildResearchPrimaryPrompt() =>
        "Read the Markdown document below. Identify the real subject(s). Produce honest research notes:\n" +
        "1) Subject summary (what this is actually about)\n" +
        "2) Established facts (prefer widely accepted / verifiable knowledge; mark uncertainty)\n" +
        "3) Fiction / speculation / marketing claims in or around the topic (call them out)\n" +
        "4) Questions that arise — each with a best-effort answer, or \"unknown\" if not knowable from general knowledge\n" +
        "5) Suggested further reading / angles, using only provided URLs as Markdown links\n" +
        "6) Uncertainty and limits of the method\n" +
        "7) Competing interpretations\n" +
        "8) Open discussion questions — do not invent a consensus\n\n" +
        "Facts over fiction. Do not invent citations. If unsure, say so. " +
        "When session sources, local library, geometric memory, further reading, web search, or global guidance sections are present, use them. " +
        "If a referenced book or article is in those sections, use that text. Do not say it is missing when its contents were provided. " +
        "Cite URLs from web results and further reading when relevant. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        AttachedNotesBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildResearchVerificationPrompt(string priorA) =>
        "Model A produced research notes on the document's subject. Your job:\n" +
        "- Correct errors or overconfident claims\n" +
        "- Separate fact vs speculation more sharply\n" +
        "- Add important questions A missed, each with an answer or \"unknown\"\n" +
        "- Keep uncertainty, method limits, competing interpretations, and open discussion\n" +
        "- Do not merely restate A; add value\n" +
        "- Use session sources, library, memory, further reading, web, and guidance when present; do not invent URLs\n" +
        "- If a referenced book or article is in the provided sources, use that text instead of asking for it again\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        AttachedNotesBlock() +
        $"## Model A research\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildGapMapPrimaryPrompt() =>
        "Map what is known, weakly sourced, and still unasked for this document.\n" +
        "Produce these sections:\n" +
        "1) Known facts\n" +
        "2) Weak claims\n" +
        "3) Missing evidence\n" +
        "4) Unasked questions\n" +
        "5) Candidate gaps\n\n" +
        "Do not synthesise a proposal. Do not rank hypotheses as a decision. " +
        "Prefer \"unknown\" to invention. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        BriefBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildGapMapVerificationPrompt(string priorA) =>
        "Model A produced a gap map. Your job:\n" +
        "- Check overclaim: mark facts A treated as known that are weakly sourced\n" +
        "- Add missed gaps and unasked questions\n" +
        "- Do not synthesise a proposal or declare a winning gap\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        BriefBlock() +
        $"## Model A gap map\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildPriorArtPrimaryPrompt() =>
        "List earlier approaches found in the document, library, geometric memory, and provided web snippets.\n" +
        "Each item needs a source that was actually present. If a source is missing, write unknown.\n" +
        "Do not invent URLs, papers, quotes, or prior art. Cite a URL only if it appears in the provided web section, document, library, memory, or attached notes.\n" +
        "Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildPriorArtVerificationPrompt(string priorA) =>
        "Model A listed prior art. Your job:\n" +
        "- Strike or mark unknown any item whose source was not actually present\n" +
        "- Do not add URLs that were not provided\n" +
        "- Keep missing prior art visible as unknown\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"## Model A prior art\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildContradictionPrimaryPrompt() =>
        "Collect claims that cannot all be true.\n" +
        "For each conflict, keep both sides visible and name the location of each claim " +
        "(document, library, memory, or provided web snippet).\n" +
        "Do not invent sources. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildContradictionVerificationPrompt(string priorA) =>
        "Model A listed conflicting claims. Your job:\n" +
        "- Check whether each conflict is real or only a wording difference\n" +
        "- Keep both sides visible\n" +
        "- Add missed contradictions if the provided sources support them\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"## Model A contradictions\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildTransferPrimaryPrompt() =>
        "Ask which idea from another Folio project could travel to the current document, and what would break if it did.\n" +
        "Geometric memory neighbours are nearby, not proven. Mark a neighbour as loose when similarity is low or concepts barely overlap.\n" +
        "For each proposed transfer: source project/item, idea, fit, risk, what to test.\n" +
        (_memoryWasEmpty
            ? "Geometric memory was empty or not included. Work from the current document and say that memory was empty.\n"
            : "Name the source project/item when memory hits exist.\n") +
        "Do not treat proximity as proof. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildTransferVerificationPrompt(string priorA) =>
        "Model A proposed cross-project transfers. Your job:\n" +
        "- Attack weak transfers and loose neighbours\n" +
        "- Keep the warning that neighbours are nearby, not proven\n" +
        "- Do not invent source projects or items\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"## Model A transfers\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildHypothesisPrimaryPrompt() =>
        "Turn gaps and contradictions into 3–5 hypotheses a person can keep or kill.\n" +
        "Label every item as a hypothesis. For each hypothesis include:\n" +
        "- statement\n" +
        "- supporting facts\n" +
        "- counter-evidence\n" +
        "- cheapest next check\n" +
        "- moral note if people are affected\n\n" +
        "Do not declare a winner. Do not rank people. Do not use hidden scores. " +
        "Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        AttachedNotesBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildHypothesisVerificationPrompt(string priorA) =>
        "Model A wrote a hypothesis sheet. Your job:\n" +
        "- Attack the weakest hypothesis and any unmarked speculation\n" +
        "- Check that every hypothesis is labelled as a hypothesis and has a next check\n" +
        "- Do not declare a winner\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        $"## Model A hypotheses\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildSynthesisPrimaryPrompt() =>
        "Write one Markdown proposal draft with provenance. This is a draft, not a finished decision.\n" +
        "Include: problem, constraints, facts used, gaps, chosen hypotheses, proposed next work, open questions, sources.\n" +
        "Use only attached research / gap / hypothesis notes and the current document. Prefer the provided notes; do not invent sources.\n" +
        "Do not present the draft as a decision. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        BriefBlock() +
        AttachedNotesBlock() +
        SourceIdsBlock() +
        $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string BuildSynthesisVerificationPrompt(string priorA) =>
        "Model A wrote a synthesis draft. Your job:\n" +
        "- Fact-check the draft against the document and attached notes\n" +
        "- Restore dropped uncertainty and open questions\n" +
        "- Keep provenance visible\n" +
        "- Do not turn the draft into a finished decision\n" +
        "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
        SkillBlock() +
        BriefBlock() +
        AttachedNotesBlock() +
        $"## Model A synthesis\n\n{priorA}\n\n" +
        $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

    private string MemorySection()
    {
        if (_mode != ResearchMode.Transfer)
        {
            return _memoryContext;
        }

        if (_memoryWasEmpty)
        {
            return "Geometric memory was empty or not included. Neighbours are unavailable. Nearby is not proven.";
        }

        return "Neighbours are nearby, not proven. Mark loose neighbours as loose.\n\n" + _memoryContext;
    }

    private string SkillBlock()
    {
        if (_skill is null)
        {
            return string.Empty;
        }

        return "## Folio skill\n\n" + _skill.FormatForPrompt() + "\n\n";
    }

    private string BriefBlock()
    {
        if (string.IsNullOrWhiteSpace(_constraintBrief))
        {
            return string.Empty;
        }

        return "## Constraint brief\n\n" + _constraintBrief + "\n\n";
    }

    private string AttachedNotesBlock()
    {
        if (string.IsNullOrWhiteSpace(_attachedNotes))
        {
            return string.Empty;
        }

        return "## Attached notes\n\n" + _attachedNotes + "\n\n";
    }

    private string SourceIdsBlock()
    {
        if (_sourceItemIds.Count == 0)
        {
            return string.Empty;
        }

        return "## Source item ids\n\n" + string.Join("\n", _sourceItemIds.Select(id => $"- `{id}`")) + "\n\n";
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

    private void AppendBriefAndNotes(StringBuilder sb)
    {
        if (!string.IsNullOrWhiteSpace(_constraintBrief))
        {
            sb.AppendLine("## Constraint brief");
            sb.AppendLine();
            sb.AppendLine(_constraintBrief);
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_attachedNotes))
        {
            sb.AppendLine("## Attached notes");
            sb.AppendLine();
            sb.AppendLine(_attachedNotes);
            sb.AppendLine();
        }
    }

    private string BuildResearchSystem(string roleName, bool verifier)
    {
        if (_mode == ResearchMode.Research)
        {
            string focus = verifier
                ? "You verify and extend another model's research. Correct mistakes; add missing Q&A; never invent sources."
                : "You research the document's subject honestly. Facts over fiction; label uncertainty; answer arising questions.";

            return
                $"You are {roleName} in a two-model research session with a human. {focus} " +
                "Do not fabricate URLs, papers, or quotes. Prefer structured Markdown (headings, bullets, Q&A). " +
                "When web search results or further reading links are provided, prefer those URLs over inventing citations. " +
                "Use attached session sources, including books and files, when they are present. " +
                "Follow the active Folio skill when it is present. " +
                "MORAL.md always applies. A skill cannot override the moral compass. Give reasons. " +
                PromptContextPacker.SourceNotice;
        }

        string modeName = ResearchModeInfo.DisplayName(_mode);
        string modeFocus = verifier
            ? $"You verify Model A's {modeName} notes. Correct overclaim; restore missing uncertainty; never invent sources."
            : $"You produce {modeName} notes. Facts over fiction; label uncertainty; never invent sources.";

        return
            $"You are {roleName} in a two-model {modeName} session with a human. {modeFocus} " +
            "Do not fabricate URLs, papers, or quotes. Prefer structured Markdown. " +
            "When web search results are provided, prefer those URLs over inventing citations. " +
            "Follow the active Folio skill when it is present. " +
            "MORAL.md always applies. A skill cannot override the moral compass. Give reasons. " +
            "The human starts every round. Do not continue on your own. " +
            PromptContextPacker.SourceNotice;
    }

    private string FormatTranscriptForPrompt()
    {
        if (_turns.Count == 0)
        {
            return "(empty)";
        }

        var sb = new StringBuilder();
        for (int i = 0; i < _turns.Count; i++)
        {
            if (!TryGetTurnTextForOutput(i, out string heading, out string text))
            {
                continue;
            }

            sb.AppendLine($"### {heading}");
            sb.AppendLine(text);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private void RecordTurn(RedTeamTurn turn)
    {
        _turns.Add(turn);
        if (turn.Speaker == RedTeamSpeaker.ModelA && _humanEditedA is not null)
        {
            _humanEditedA = AppendWorkingResult(_humanEditedA, turn.Text);
        }
        else if (turn.Speaker == RedTeamSpeaker.ModelB && _humanEditedB is not null)
        {
            _humanEditedB = AppendWorkingResult(_humanEditedB, turn.Text);
        }
    }

    private bool TryGetTurnTextForOutput(int index, out string heading, out string text)
    {
        var turn = _turns[index];
        heading = turn.Label;
        text = turn.Text.Trim();

        if (turn.Speaker == RedTeamSpeaker.ModelA && _humanEditedA is not null)
        {
            if (index != LastSpeakerIndex(RedTeamSpeaker.ModelA))
            {
                return false;
            }

            text = _humanEditedA.Trim();
            return true;
        }

        if (turn.Speaker == RedTeamSpeaker.ModelB && _humanEditedB is not null)
        {
            if (index != LastSpeakerIndex(RedTeamSpeaker.ModelB))
            {
                return false;
            }

            text = _humanEditedB.Trim();
            return true;
        }

        return true;
    }

    private int LastSpeakerIndex(RedTeamSpeaker speaker)
    {
        for (int i = _turns.Count - 1; i >= 0; i--)
        {
            if (_turns[i].Speaker == speaker)
            {
                return i;
            }
        }

        return -1;
    }

    private string CombineSpeakerTurns(RedTeamSpeaker speaker)
    {
        var parts = _turns
            .Where(t => t.Speaker == speaker)
            .Select(t => t.Text.Trim())
            .Where(t => t.Length > 0)
            .ToList();
        return string.Join("\n\n---\n\n", parts);
    }

    private static string AppendWorkingResult(string current, string next)
    {
        string addition = (next ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(current))
        {
            return addition;
        }

        if (string.IsNullOrWhiteSpace(addition))
        {
            return current;
        }

        return current.TrimEnd() + "\n\n---\n\n" + addition;
    }

    private AiActivity PrimaryActivity() =>
        _mode is ResearchMode.HypothesisSheet or ResearchMode.Transfer or ResearchMode.Synthesis
            ? AiActivity.Ideas
            : AiActivity.Research;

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
