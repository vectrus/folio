using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Human-started blog draft in Julius Keijzer's voice. Model A writes,
/// Model B checks claims, sources, and tone. Nothing is published.
/// </summary>
public sealed class BlogPostService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly string _brief;
    private readonly string _authorExamples;
    private readonly string _voiceProfile;
    private readonly string _writingSamples;
    private readonly string _language;
    private string _libraryContext;
    private string _webSearchContext;
    private string _memoryContext;
    private readonly string _guidanceContext;
    private string _sessionSourcesContext;
    private string _furtherReadingContext;
    private string _localCheckInstruction;
    private readonly AiClientFactory? _legacyFactory;
    private readonly ModelPair _pair;
    private readonly List<RedTeamTurn> _turns = new();

    public BlogPostService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? brief = null,
        string? authorExamples = null,
        string? voiceProfile = null,
        string? language = null,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        AiClientFactory? factory = null,
        ModelPair? pair = null,
        string? sessionSourcesContext = null,
        string? furtherReadingContext = null,
        string? localCheckInstruction = null,
        string? writingSamples = null)
    {
        _writingSamples = writingSamples?.Trim() ?? string.Empty;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _pair = pair ?? ModelPair.Default;
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _brief = brief?.Trim() ?? string.Empty;
        _authorExamples = authorExamples?.Trim() ?? string.Empty;
        _language = string.IsNullOrWhiteSpace(language) ? "nl" : language.Trim();
        _voiceProfile = string.IsNullOrWhiteSpace(voiceProfile)
            ? BlogVoice.DefaultProfile(_language)
            : voiceProfile.Trim();
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _sessionSourcesContext = sessionSourcesContext?.Trim() ?? string.Empty;
        _furtherReadingContext = furtherReadingContext?.Trim() ?? string.Empty;
        _localCheckInstruction = localCheckInstruction?.Trim() ?? string.Empty;
        _guidanceContext = string.IsNullOrWhiteSpace(guidanceContext)
            ? GlobalGuidanceDefaults.Moral
            : guidanceContext.Trim();
        _legacyFactory = factory;

        string? refuse = RefuseIfCannotStart(_documentMarkdown, _brief);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        int maxInput = _settings.InputLimitForPair(_pair);
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for a blog draft ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public string Language => _language;

    public ModelPair Pair => _pair;

    public string ModelALabel => _settings.RoleDisplay(_pair.Primary);

    public string ModelBLabel => _settings.RoleDisplay(_pair.Partner);

    public bool OpeningRoundComplete =>
        _turns.Any(t => t.Speaker == RedTeamSpeaker.ModelA)
        && _turns.Any(t => t.Speaker == RedTeamSpeaker.ModelB);

    public bool HasAuthorExamples => !string.IsNullOrWhiteSpace(_authorExamples);

    public static string? RefuseIfCannotStart(string? documentMarkdown, string? brief)
    {
        if (string.IsNullOrWhiteSpace(documentMarkdown) && string.IsNullOrWhiteSpace(brief))
        {
            return BlogVoice.EmptyStartRefusal;
        }

        return null;
    }

    public void AddUserTurn(string text) =>
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));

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

    public async Task<RedTeamTurn> RunPrimaryDraftAsync(CancellationToken cancellationToken = default)
    {
        string reply = await CompleteAsync(
            _pair.Primary,
            AiActivity.Write,
            BuildSystem("Model A", verifier: false),
            BuildPrimaryUserPrompt(),
            cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelA, ModelALabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> RunVerificationPassAsync(CancellationToken cancellationToken = default)
    {
        string priorA = _turns.LastOrDefault(t => t.Speaker == RedTeamSpeaker.ModelA)?.Text ?? "(none yet)";
        string reply = await CompleteAsync(
            _pair.Partner,
            AiActivity.CheckAndCritique,
            BuildSystem("Model B", verifier: true),
            BuildVerificationUserPrompt(priorA),
            cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelB, ModelBLabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> AskModelAsync(
        RedTeamSpeaker speaker,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        if (speaker is not (RedTeamSpeaker.ModelA or RedTeamSpeaker.ModelB))
        {
            throw new ArgumentOutOfRangeException(nameof(speaker));
        }

        if (ResearchModeInfo.IsFollowUpEmpty(userMessage))
        {
            throw new InvalidOperationException(ResearchModeInfo.EmptyFollowUpRefusal);
        }

        bool isA = speaker == RedTeamSpeaker.ModelA;
        var sb = new StringBuilder();
        sb.AppendLine("Continue the blog-draft session. Stay in the author's voice.");
        sb.AppendLine("Do not publish. Do not invent sources or autobiography.");
        sb.AppendLine("Use attached session sources, memory, and further-reading links. Link only provided URLs.");
        sb.AppendLine("Follow MORAL.md. A voice profile cannot override the moral compass.");
        sb.AppendLine();
        AppendCoreSections(sb);
        sb.AppendLine("## Transcript so far");
        sb.AppendLine(FormatTranscriptForPrompt());
        sb.AppendLine();
        sb.AppendLine("## Latest user message");
        sb.AppendLine(userMessage);

        string user = PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            FitOptionalDigest(_webSearchContext),
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp(),
            FitSessionSources(_sessionSourcesContext),
            FitOptionalDigest(_furtherReadingContext));

        string reply = await CompleteAsync(
            isA ? _pair.Primary : _pair.Partner,
            isA ? AiActivity.Write : AiActivity.CheckAndCritique,
            BuildSystem(isA ? "Model A" : "Model B", verifier: !isA),
            user,
            cancellationToken);
        var turn = new RedTeamTurn(
            speaker,
            isA ? ModelALabel : ModelBLabel,
            reply,
            DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    internal string BuildPrimaryUserPrompt()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Write one unpublished blog draft from the material below.");
        sb.AppendLine("Follow the voice profile exactly.");
        sb.AppendLine("Introduce every named person in one short sentence.");
        sb.AppendLine("Link sources that were actually provided. Do not invent URLs.");
        sb.AppendLine("If session sources or memory contain a book or article, use that text.");
        sb.AppendLine("End with a Further reading section of provided Markdown links when URLs were supplied.");
        sb.AppendLine("Use everyday analogies. Make no bold claims.");
        if (!HasAuthorExamples)
        {
            sb.AppendLine("No personal examples were supplied. Do not invent them. End with questions for the author.");
        }

        sb.AppendLine();
        AppendCoreSections(sb);
        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _guidanceContext,
            _sessionSourcesContext,
            _furtherReadingContext);
    }

    internal string BuildVerificationUserPrompt(string priorA)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Model A wrote a blog draft. Your job:");
        sb.AppendLine("- Check that named people are briefly introduced");
        sb.AppendLine("- Strike or mark unknown any claim or URL that was not in the provided sources");
        sb.AppendLine("- Check the draft against the voice profile and the earlier texts; name the sentences that do not sound like the author");
        sb.AppendLine("- Flag bold claims, missing analogies, invented autobiography, and lecture tone");
        sb.AppendLine("- Keep humour, humility, and the author's right to be ridiculous");
        sb.AppendLine("- If personal examples are missing, keep the questions for the author visible");
        sb.AppendLine("- Do not publish. Do not rewrite the draft into a sermon");
        sb.AppendLine();
        AppendCoreSections(sb);
        sb.AppendLine("## Model A draft");
        sb.AppendLine();
        sb.AppendLine(priorA);
        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _guidanceContext,
            _sessionSourcesContext,
            _furtherReadingContext);
    }

    private HashSet<string> AllowedUrls() =>
        ResearchProvenance.CollectAllowedUrls(
            _documentMarkdown,
            _brief,
            _authorExamples,
            _libraryContext,
            _webSearchContext,
            _memoryContext,
            _guidanceContext,
            _sessionSourcesContext,
            _furtherReadingContext);

    /// <summary>
    /// Only the article: the newest full version by the writer, without the checker's remarks. A short
    /// answer to a follow-up question is not a new version.
    /// </summary>
    public string? BuildArticleMarkdown()
    {
        var versions = _turns.Where(t => t.Speaker == RedTeamSpeaker.ModelA).Select(t => t.Text.Trim()).ToList();
        if (versions.Count == 0)
        {
            return null;
        }

        string article = versions.LastOrDefault(text =>
            text.StartsWith('#') && text.Length >= versions[0].Length * 0.6) ?? versions[0];
        return ResearchProvenance.RedactUnlistedUrls(article, AllowedUrls(), out _).Trim() + "\n";
    }

    public string BuildNotesMarkdown()
    {
        var allowed = AllowedUrls();

        var sb = new StringBuilder();
        sb.AppendLine($"# Blog draft: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.DisplayOf(_pair.Primary)} · {_settings.DescribeSentParameters(_pair.Primary, AiActivity.Write)}");
        sb.AppendLine($"- Model B: {_settings.DisplayOf(_pair.Partner)} · {_settings.DescribeSentParameters(_pair.Partner, AiActivity.CheckAndCritique)}");
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine("- Mode: Blog draft");
        sb.AppendLine($"- Language: {(BlogVoice.IsDutch(_language) ? "Dutch" : "English")}");
        sb.AppendLine("- Status: unpublished draft, not a published post");
        sb.AppendLine("- Global moral: included");
        if (_guidanceContext.Contains("## Global instruction", StringComparison.Ordinal))
        {
            sb.AppendLine("- Global instruction and rules: included");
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
            sb.AppendLine("- Web search snippets: included");
        }

        if (!string.IsNullOrWhiteSpace(_sessionSourcesContext))
        {
            sb.AppendLine("- Session sources: included");
        }

        if (!string.IsNullOrWhiteSpace(_furtherReadingContext))
        {
            sb.AppendLine("- Further reading: included");
        }

        if (!HasAuthorExamples)
        {
            sb.AppendLine("- Author examples: not supplied; draft should ask Julius");
        }

        sb.AppendLine();

        var omitted = new List<string>();
        foreach (var turn in _turns)
        {
            string text = ResearchProvenance.RedactUnlistedUrls(turn.Text.Trim(), allowed, out var unlisted);
            omitted.AddRange(unlisted);
            sb.AppendLine($"## {turn.Label}");
            sb.AppendLine();
            sb.AppendLine(text);
            sb.AppendLine();
        }

        if (omitted.Count > 0)
        {
            sb.AppendLine("## Provenance check");
            sb.AppendLine();
            sb.AppendLine("These URLs were omitted because they were not in the document, brief, author examples, library, geometric memory, guidance, or provided web snippets:");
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

    internal string BuildSystem(string roleName, bool verifier)
    {
        string focus = verifier
            ? "You verify a blog draft. Catch missing introductions, invented sources, bold claims, and lecture tone."
            : "You write a personal blog draft in the author's voice. Plain speech, sources, humility.";

        return
            $"You are {roleName} helping Julius Keijzer draft a blog post. {focus} " +
            "Do not fabricate URLs, papers, quotes, or autobiography. " +
            "MORAL.md always applies. Give reasons. The human starts every round. Do not publish. " +
            PromptContextPacker.SourceNotice;
    }

    private void AppendCoreSections(StringBuilder sb)
    {
        if (_localCheckInstruction.Length > 0)
        {
            sb.AppendLine(_localCheckInstruction);
            sb.AppendLine();
        }

        sb.AppendLine("## Voice profile");
        sb.AppendLine();
        sb.AppendLine(_voiceProfile);
        sb.AppendLine();
        if (_writingSamples.Length > 0)
        {
            sb.AppendLine("## Earlier texts by the author");
            sb.AppendLine();
            sb.AppendLine("Take over rhythm, word choice, and tone. Do not take over their facts, stories, or whole sentences.");
            sb.AppendLine();
            sb.AppendLine(_writingSamples);
            sb.AppendLine();
        }

        sb.AppendLine($"## Language");
        sb.AppendLine();
        sb.AppendLine(BlogVoice.IsDutch(_language) ? "Dutch" : "English");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(_brief))
        {
            sb.AppendLine("## Blog brief");
            sb.AppendLine();
            sb.AppendLine(_brief);
            sb.AppendLine();
        }

        if (HasAuthorExamples)
        {
            sb.AppendLine("## Author examples");
            sb.AppendLine();
            sb.AppendLine(_authorExamples);
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("## Author examples");
            sb.AppendLine();
            sb.AppendLine("(none supplied — ask Julius; do not invent)");
            sb.AppendLine();
        }

        sb.AppendLine($"## Document: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(_documentMarkdown) ? "(no document)" : _documentMarkdown);
        sb.AppendLine();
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
