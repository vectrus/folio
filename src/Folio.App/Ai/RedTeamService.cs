using System.Text;
using Folio.App.Library;

namespace Folio.App.Ai;

public enum RedTeamSpeaker
{
    User,
    ModelA,
    ModelB,
}

public sealed record RedTeamTurn(RedTeamSpeaker Speaker, string Label, string Text, DateTimeOffset At);

public sealed class RedTeamService
{
    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly string _libraryContext;
    private readonly string _webSearchContext;
    private readonly string _memoryContext;
    private readonly string _guidanceContext;
    private readonly List<RedTeamTurn> _turns = new();

    public RedTeamService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        string? libraryContext = null,
        string? webSearchContext = null,
        string? memoryContext = null,
        string? guidanceContext = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle;
        _documentMarkdown = documentMarkdown ?? string.Empty;
        _libraryContext = libraryContext?.Trim() ?? string.Empty;
        _webSearchContext = webSearchContext?.Trim() ?? string.Empty;
        _memoryContext = memoryContext?.Trim() ?? string.Empty;
        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;

        int maxInput = _settings.ClampMaxInputCharacters();
        if (_documentMarkdown.Length > maxInput)
        {
            throw new InvalidOperationException(
                $"Document is too large for red-team ({_documentMarkdown.Length:N0} characters; " +
                $"limit is {maxInput:N0}). Raise Max input characters in Settings.");
        }
    }

    public IReadOnlyList<RedTeamTurn> Turns => _turns;

    public string ModelALabel => $"A ({_settings.ModelADisplay})";
    public string ModelBLabel => $"B ({_settings.ModelBDisplay})";

    public void AddUserTurn(string text)
    {
        _turns.Add(new RedTeamTurn(RedTeamSpeaker.User, "You", text.Trim(), DateTimeOffset.Now));
    }

    public async Task<RedTeamTurn> RunOpeningCritiqueAAsync(CancellationToken cancellationToken = default)
    {
        string system = BuildAdvocateSystem("Model A", primary: true);
        string user =
            $"Red-team this Markdown document as a devil's advocate. Be concrete and actionable.\n" +
            "When local library, geometric memory, web search, or global guidance sections are present, use them to ground critique; do not invent URLs.\n" +
            "Apply the global moral checks when they are present.\n\n" +
            $"# Document: {_documentTitle}\n\n{_documentMarkdown}";

        user = PromptContextPacker.AppendOptionalSections(
            user, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext);

        string reply = await CompleteAsync(_settings.ModelAProvider, _settings.ModelAId, system, user, cancellationToken);
        var turn = new RedTeamTurn(RedTeamSpeaker.ModelA, ModelALabel, reply, DateTimeOffset.Now);
        _turns.Add(turn);
        return turn;
    }

    public async Task<RedTeamTurn> RunOpeningCritiqueBAsync(CancellationToken cancellationToken = default)
    {
        string priorA = _turns.LastOrDefault(t => t.Speaker == RedTeamSpeaker.ModelA)?.Text ?? "(none yet)";
        string system = BuildAdvocateSystem("Model B", primary: false);
        string user =
            $"The document is below. Model A already raised critique. Your job: challenge weak points in A's critique, " +
            $"add risks A missed, and avoid repeating A.\n\n" +
            $"## Model A critique\n\n{priorA}\n\n" +
            $"## Document: {_documentTitle}\n\n{_documentMarkdown}";

        user = PromptContextPacker.AppendOptionalSections(
            user, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext);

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
        string system = BuildAdvocateSystem(isA ? "Model A" : "Model B", primary: isA);

        var sb = new StringBuilder();
        sb.AppendLine($"Continue the red-team session on document \"{_documentTitle}\".");
        sb.AppendLine("Use the transcript and document. Stay in devil's-advocate mode. Be concise.");
        sb.AppendLine();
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
        sb.AppendLine($"# Red-team notes: {_documentTitle}");
        sb.AppendLine();
        sb.AppendLine($"- Model A: {_settings.ModelADisplay}");
        sb.AppendLine($"- Model B: {_settings.ModelBDisplay}");
        sb.AppendLine($"- Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        if (!string.IsNullOrWhiteSpace(_guidanceContext))
        {
            sb.AppendLine("- Global instruction, rules, and moral: included");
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
        int budget = Math.Min(12_000, Math.Max(0, maxInput / 5));
        if (digest.Length <= budget)
        {
            return digest;
        }

        return digest[..Math.Max(0, budget - 15)].TrimEnd() + "\n…(truncated)";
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
            "When global instruction, rules, or moral sections are present, follow them and give reasons. " +
            "Prefer bullets. Markdown OK. No need to rewrite the whole document unless asked.";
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
