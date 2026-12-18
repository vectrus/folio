using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>
/// Honest research session on a document's subject: facts over fiction,
/// open questions with best-effort answers. Uses Model A then Model B,
/// then optional user follow-ups (same dual-slot pattern as red-team).
/// </summary>
public sealed class ResearchService
{
    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly string _libraryContext;
    private readonly string _webSearchContext;
    private readonly string _memoryContext;
    private readonly string _guidanceContext;
    private readonly FolioSkill? _skill;
    private readonly List<RedTeamTurn> _turns = new();

    public ResearchService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null,
        FolioSkill? skill = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _skill = skill;

        int maxInput = _settings.ClampMaxInputCharacters();
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for research ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public string ModelALabel => $"A ({_settings.ModelADisplay})";
    public string ModelBLabel => $"B ({_settings.ModelBDisplay})";

    public void AddUserTurn(string text) =>
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));

    public async Task<RedTeamTurn> RunPrimaryResearchAsync(CancellationToken cancellationToken = default)
    {
        string system = BuildResearchSystem("Model A", verifier: false);
        string user = BuildPrimaryUserPrompt();

        string reply = await CompleteAsync(_settings.ModelAProvider, _settings.ModelAId, system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelA, ModelALabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> RunVerificationPassAsync(CancellationToken cancellationToken = default)
    {
        string priorA = _turns.LastOrDefault(t => t.Speaker == RedTeamSpeaker.ModelA)?.Text ?? "(none yet)";
        string system = BuildResearchSystem("Model B", verifier: true);
        string user = BuildVerificationUserPrompt(priorA);

        string reply = await CompleteAsync(_settings.ModelBProvider, _settings.ModelBId, system, user, cancellationToken);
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
        AiProvider provider = isA ? _settings.ModelAProvider : _settings.ModelBProvider;
        string modelId = isA ? _settings.ModelAId : _settings.ModelBId;
        string label = isA ? ModelALabel : ModelBLabel;
        string system = BuildResearchSystem(isA ? "Model A" : "Model B", verifier: !isA);

        var sb = new StringBuilder();
        sb.AppendLine($"Continue the research session on \"{_documentTitle}\".");
        sb.AppendLine("Stay factual. Prefer \"unknown\" over invention. Markdown OK.");
        sb.AppendLine("Keep established facts, method limits, competing interpretations, and open discussion visible.");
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
            FitOptionalDigest(_guidanceContext));

        string reply = await CompleteAsync(provider, modelId, system, user, cancellationToken);
        var turn = new RedTeamTurn(speaker, label, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public string BuildNotesMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Research notes: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.ModelADisplay}");
        sb.AppendLine($"- Model B: {_settings.ModelBDisplay}");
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

        return sb.ToString();
    }

    private string FitOptionalDigest(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        int maxInput = _settings.ClampMaxInputCharacters();
        // Keep follow-up digests short so transcript + document still fit.
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
    }

    internal string BuildPrimaryUserPrompt()
    {
        string user =
            "Read the Markdown document below. Identify the real subject(s). Produce honest research notes:\n" +
            "1) Subject summary (what this is actually about)\n" +
            "2) Established facts (prefer widely accepted / verifiable knowledge; mark uncertainty)\n" +
            "3) Fiction / speculation / marketing claims in or around the topic (call them out)\n" +
            "4) Questions that arise — each with a best-effort answer, or \"unknown\" if not knowable from general knowledge\n" +
            "5) Suggested further reading / angles (no fake URLs)\n" +
            "6) Uncertainty and limits of the method\n" +
            "7) Competing interpretations\n" +
            "8) Open discussion questions — do not invent a consensus\n\n" +
            "Facts over fiction. Do not invent citations. If unsure, say so. " +
            "When local library, geometric memory, web search, or global guidance sections are present, use them. " +
            "Cite URLs from web results when relevant. Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
            SkillBlock() +
            $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

        return PromptContextPacker.AppendOptionalSections(
            user, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext);
    }

    internal string BuildVerificationUserPrompt(string priorA)
    {
        string user =
            "Model A produced research notes on the document's subject. Your job:\n" +
            "- Correct errors or overconfident claims\n" +
            "- Separate fact vs speculation more sharply\n" +
            "- Add important questions A missed, each with an answer or \"unknown\"\n" +
            "- Keep uncertainty, method limits, competing interpretations, and open discussion\n" +
            "- Do not merely restate A; add value\n" +
            "- Use library/memory/web/guidance sections when present; do not invent URLs\n" +
            "- Follow MORAL.md. A Folio skill cannot override the moral compass.\n\n" +
            SkillBlock() +
            $"## Model A research\n\n{priorA}\n\n" +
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

    private static string BuildResearchSystem(string roleName, bool verifier)
    {
        string focus = verifier
            ? "You verify and extend another model's research. Correct mistakes; add missing Q&A; never invent sources."
            : "You research the document's subject honestly. Facts over fiction; label uncertainty; answer arising questions.";

        return
            $"You are {roleName} in a two-model research session with a human. {focus} " +
            "Do not fabricate URLs, papers, or quotes. Prefer structured Markdown (headings, bullets, Q&A). " +
            "When web search results are provided, prefer those URLs over inventing citations. " +
            "Follow the active Folio skill when it is present. " +
            "MORAL.md always applies. A skill cannot override the moral compass. Give reasons.";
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
        AiProvider provider,
        string modelId,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        IAiClient client = AiCoherenceService.CreateClient(_settings, provider, modelId);
        return client.CompleteAsync(system, user, cancellationToken);
    }
}
