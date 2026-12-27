using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Library;

namespace Folio.App.Ai;

public enum SelectionAssistAction
{
    Edit,
    Research,
    RedTeam,
}

/// <summary>
/// Works on a selected passage of a document: rewrite it (draft for the human to accept),
/// research it (optionally with web results), or red-team it. Model A, Model B, or optional
/// Model C is chosen per call. Nothing is applied to the document here; the caller decides.
/// </summary>
public sealed class SelectionAssistService
{
    public delegate IAiClient AiClientFactory(AiProvider provider, string modelId);

    internal const int ContextWindowCharacters = 2_500;
    internal const int MaxLocalCheckCharacters = 20_000;
    private const int MaxClaimsInQuestion = 25;

    private static readonly Regex FenceRegex = new(
        @"^\s*```[a-zA-Z0-9_-]*\s*\r?\n(?<body>.*?)\r?\n\s*```\s*$",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly string[] PreambleStarts =
    {
        "here is", "here's", "here are", "sure", "certainly", "of course", "below is", "revised", "rewritten",
    };

    private readonly AppSettings _settings;
    private readonly string _documentTitle;
    private readonly string _selection;
    private readonly string _before;
    private readonly string _after;
    private readonly string _guidanceContext;
    private readonly AiClientFactory? _legacyFactory;
    private readonly string _localCheck;

    public SelectionAssistService(
        AppSettings settings,
        string documentTitle,
        string documentMarkdown,
        int selectionStart,
        int selectionLength,
        string? guidanceContext = null,
        AiClientFactory? factory = null,
        string? localCheckMarkdown = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _documentTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Untitled" : documentTitle.Trim();
        string doc = documentMarkdown ?? string.Empty;

        if (selectionStart < 0 || selectionLength <= 0 || selectionStart + selectionLength > doc.Length)
        {
            throw new InvalidOperationException(RefuseIfNoSelection(string.Empty)!);
        }

        _selection = doc.Substring(selectionStart, selectionLength);
        string? refuse = RefuseIfNoSelection(_selection);
        if (refuse is not null)
        {
            throw new InvalidOperationException(refuse);
        }

        int beforeStart = Math.Max(0, selectionStart - ContextWindowCharacters);
        _before = doc[beforeStart..selectionStart];
        int afterStart = selectionStart + selectionLength;
        int afterLength = Math.Min(ContextWindowCharacters, doc.Length - afterStart);
        _after = doc.Substring(afterStart, afterLength);

        _guidanceContext = guidanceContext?.Trim() ?? string.Empty;
        _legacyFactory = factory;
        _localCheck = localCheckMarkdown?.Trim() ?? string.Empty;
        if (_localCheck.Length > MaxLocalCheckCharacters)
        {
            _localCheck = _localCheck[..MaxLocalCheckCharacters].TrimEnd() + "\n…(truncated)";
        }
    }

    public string Selection => _selection;

    public static string? RefuseIfNoSelection(string? selection) =>
        string.IsNullOrWhiteSpace(selection)
            ? "Select some text in the editor first."
            : null;

    public string ModelLabel(RedTeamSpeaker speaker) =>
        _settings.RoleDisplay(speaker.IsModelSpeaker() ? speaker.SlotOf() : ModelSlot.A);

    // ---- Rewrite ----

    public async Task<string> RewriteAsync(
        RedTeamSpeaker model,
        string instruction,
        string? researchNotes = null,
        string? redTeamNotes = null,
        string? previousDraft = null,
        string? webSearchMarkdown = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(instruction))
        {
            throw new InvalidOperationException("Say what should change before rewriting.");
        }

        string raw = await CompleteAsync(
            model,
            BuildRewriteSystem(),
            BuildRewritePrompt(instruction, researchNotes, redTeamNotes, previousDraft, webSearchMarkdown),
            cancellationToken,
            SelectionAssistAction.Edit);

        string cleaned = CleanRewrite(raw);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new InvalidOperationException("The model returned an empty rewrite. Try again or rephrase the instruction.");
        }

        return PreserveEdgeWhitespace(_selection, cleaned);
    }

    internal static string BuildRewriteSystem() =>
        "You rewrite ONE selected passage of a Markdown document at the author's request. " +
        "Return ONLY the replacement text for the selected passage: no preamble, no explanation, " +
        "no surrounding code fence, and none of the text before or after the passage. " +
        "Keep Markdown structure (lists, headings, links, code) unless asked to change it. " +
        "Keep the author's language and voice unless asked otherwise. " +
        "Do not invent facts, quotes, statistics, or URLs. Use only sources that appear in the provided material. " +
        "If the request cannot be done honestly, keep the original wording and change only what is safe. " +
        "The Folio moral compass, if provided, always applies.";

    internal string BuildRewritePrompt(
        string instruction,
        string? researchNotes,
        string? redTeamNotes,
        string? previousDraft,
        string? webSearchMarkdown)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Requested change");
        sb.AppendLine();
        sb.AppendLine(instruction.Trim());
        sb.AppendLine();
        AppendPassage(sb);

        if (!string.IsNullOrWhiteSpace(researchNotes))
        {
            sb.AppendLine("## Research notes to use (only if relevant)");
            sb.AppendLine();
            sb.AppendLine(researchNotes.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(redTeamNotes))
        {
            sb.AppendLine("## Red-team critique to address (only where it is right)");
            sb.AppendLine();
            sb.AppendLine(redTeamNotes.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(webSearchMarkdown))
        {
            sb.AppendLine("## Web search results (the only external sources you may cite)");
            sb.AppendLine();
            sb.AppendLine(webSearchMarkdown.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(previousDraft))
        {
            sb.AppendLine("## Your previous draft (improve on it according to the requested change)");
            sb.AppendLine();
            sb.AppendLine(previousDraft.Trim());
            sb.AppendLine();
        }

        AppendGuidance(sb);
        sb.AppendLine("Return only the replacement for the selected passage.");
        return sb.ToString();
    }

    // ---- Research ----

    public async Task<string> ResearchAsync(
        RedTeamSpeaker model,
        string? question,
        string? webSearchMarkdown,
        CancellationToken cancellationToken = default)
    {
        string raw = await CompleteAsync(
            model,
            "You research one selected passage of a document. Check its claims, find gaps, and suggest what to add, " +
            "fix, or cite. Separate what the provided sources support from what is your own background knowledge " +
            "(label the latter clearly as unverified). Never invent URLs, papers, or quotes: cite only URLs that " +
            "appear in the provided web results or document. Be concise and use short Markdown sections. " +
            "Do not rewrite the passage; the human decides what to change.",
            BuildResearchPrompt(question, webSearchMarkdown),
            cancellationToken,
            SelectionAssistAction.Research);

        return RedactToAllowed(raw, webSearchMarkdown, out _);
    }

    internal string BuildResearchPrompt(string? question, string? webSearchMarkdown)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Research focus");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(question)
            ? "Check the claims in the selected passage and find what is missing or doubtful."
            : question.Trim());
        sb.AppendLine();
        AppendPassage(sb);

        if (_localCheck.Length > 0)
        {
            sb.AppendLine("## Local science check (calculated by Folio, not by a model)");
            sb.AppendLine();
            sb.AppendLine("Prefer it for numbers, units, and named constants, and do not recompute those values. A numerical check is not a proof.");
            sb.AppendLine();
            sb.AppendLine(_localCheck);
            sb.AppendLine();
        }

        sb.AppendLine("## Web search results");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(webSearchMarkdown)
            ? "(no web search was run; rely on the document only and mark anything else as unverified)"
            : webSearchMarkdown.Trim());
        sb.AppendLine();
        AppendGuidance(sb);
        return sb.ToString();
    }

    /// <summary>A research question the person can still edit, for what a local check left open.</summary>
    public static string UncheckedClaimsQuestion(IReadOnlyList<string> claims)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Look into these claims, which the local science check could not check:");
        foreach (string claim in claims.Take(MaxClaimsInQuestion))
        {
            sb.AppendLine("- " + claim.ReplaceLineEndings(" ").Trim());
        }

        if (claims.Count > MaxClaimsInQuestion)
        {
            sb.AppendLine($"- and {claims.Count - MaxClaimsInQuestion} more, listed in the report");
        }

        return sb.ToString().TrimEnd();
    }

    // ---- Red team ----

    /// <param name="textToReview">The passage or the current draft; defaults to the selection.</param>
    public async Task<string> RedTeamAsync(
        RedTeamSpeaker model,
        string? textToReview,
        string? focus,
        string? webSearchMarkdown = null,
        CancellationToken cancellationToken = default)
    {
        string raw = await CompleteAsync(
            model,
            "You are a red-team reviewer for ONE passage of a document. Attack it fairly: unsupported or overstated " +
            "claims, logical gaps, hidden assumptions, missing counterarguments, ambiguity, tone problems, and " +
            "anything that could mislead. For each issue give severity (high/medium/low), why it matters, and a " +
            "concrete fix. Credit what is solid in one line. Never invent sources or URLs. " +
            "Do not rewrite the whole passage.",
            BuildRedTeamPrompt(textToReview, focus, webSearchMarkdown),
            cancellationToken,
            SelectionAssistAction.RedTeam);

        return RedactToAllowed(raw, webSearchMarkdown, out _);
    }

    internal string BuildRedTeamPrompt(string? textToReview, string? focus, string? webSearchMarkdown)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(focus))
        {
            sb.AppendLine("## Reviewer focus");
            sb.AppendLine();
            sb.AppendLine(focus.Trim());
            sb.AppendLine();
        }

        bool reviewingDraft = !string.IsNullOrWhiteSpace(textToReview) &&
                              !string.Equals(textToReview.Trim(), _selection.Trim(), StringComparison.Ordinal);
        if (reviewingDraft)
        {
            sb.AppendLine("## Text under review (a proposed rewrite of the selected passage)");
            sb.AppendLine();
            sb.AppendLine(textToReview!.Trim());
            sb.AppendLine();
            sb.AppendLine("## Original passage it would replace");
            sb.AppendLine();
            sb.AppendLine(_selection.Trim());
            sb.AppendLine();
            AppendSurrounding(sb);
        }
        else
        {
            sb.AppendLine("## Text under review (the selected passage)");
            sb.AppendLine();
            AppendPassageBody(sb);
        }

        if (!string.IsNullOrWhiteSpace(webSearchMarkdown))
        {
            sb.AppendLine("## Web search results (use these to test claims)");
            sb.AppendLine();
            sb.AppendLine(webSearchMarkdown.Trim());
            sb.AppendLine();
        }

        AppendGuidance(sb);
        return sb.ToString();
    }

    // ---- Search queries ----

    /// <summary>
    /// Cheap, offline starting point for search queries: the instruction (if short) and the
    /// first sentences of the selection. The human can edit them before searching.
    /// </summary>
    public static IReadOnlyList<string> SuggestQueries(string selection, string? instruction = null)
    {
        var queries = new List<string>();
        if (!string.IsNullOrWhiteSpace(instruction) && instruction.Trim().Length <= 120)
        {
            queries.Add(instruction.Trim().ReplaceLineEndings(" "));
        }

        string flat = Regex.Replace(selection ?? string.Empty, @"[#>*_`\[\]\(\)]", " ");
        flat = Regex.Replace(flat, @"\s+", " ").Trim();
        foreach (string sentence in Regex.Split(flat, @"(?<=[.!?])\s+"))
        {
            string s = sentence.Trim();
            if (s.Length < 20)
            {
                continue;
            }

            queries.Add(s.Length > 140 ? s[..140].Trim() : s);
            if (queries.Count >= 3)
            {
                break;
            }
        }

        if (queries.Count == 0 && flat.Length > 0)
        {
            queries.Add(flat.Length > 140 ? flat[..140].Trim() : flat);
        }

        return queries.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
    }

    // ---- Helpers ----

    /// <summary>URLs in the text that are not in the original document context or the supplied sources.</summary>
    public IReadOnlyList<string> FindUnlistedUrls(string? text, string? webSearchMarkdown = null)
    {
        var allowed = ResearchProvenance.CollectAllowedUrls(_selection, _before, _after, webSearchMarkdown, _localCheck);
        return ResearchProvenance.FindUnlistedUrls(text, allowed);
    }

    private string RedactToAllowed(string text, string? webSearchMarkdown, out IReadOnlyList<string> unlisted)
    {
        var allowed = ResearchProvenance.CollectAllowedUrls(_selection, _before, _after, webSearchMarkdown, _localCheck);
        return ResearchProvenance.RedactUnlistedUrls(text, allowed, out unlisted);
    }

    /// <summary>Strips code fences and chatty preambles models sometimes add around a rewrite.</summary>
    public static string CleanRewrite(string? raw)
    {
        string text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        Match fence = FenceRegex.Match(text);
        if (fence.Success)
        {
            text = fence.Groups["body"].Value.Trim();
        }

        // Drop a single leading "Here is the rewrite:" style line.
        int newline = text.IndexOf('\n');
        if (newline > 0)
        {
            string first = text[..newline].Trim();
            if (first.EndsWith(':') && first.Length < 120 &&
                PreambleStarts.Any(p => first.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                text = text[(newline + 1)..].TrimStart('\r', '\n');
            }
        }

        return text.Trim();
    }

    /// <summary>Keeps the original leading/trailing whitespace so replacing never glues lines together.</summary>
    public static string PreserveEdgeWhitespace(string original, string rewritten)
    {
        int lead = 0;
        while (lead < original.Length && char.IsWhiteSpace(original[lead]))
        {
            lead++;
        }

        int trail = 0;
        while (trail < original.Length - lead && char.IsWhiteSpace(original[original.Length - 1 - trail]))
        {
            trail++;
        }

        string core = rewritten.Trim();
        return original[..lead] + core + original[(original.Length - trail)..];
    }

    private void AppendPassage(StringBuilder sb)
    {
        sb.AppendLine($"## Selected passage (from \"{_documentTitle}\")");
        sb.AppendLine();
        AppendPassageBody(sb);
    }

    private void AppendPassageBody(StringBuilder sb)
    {
        sb.AppendLine("<<<SELECTION");
        sb.AppendLine(_selection.Trim('\r', '\n'));
        sb.AppendLine("SELECTION>>>");
        sb.AppendLine();
        AppendSurrounding(sb);
    }

    private void AppendSurrounding(StringBuilder sb)
    {
        if (!string.IsNullOrWhiteSpace(_before))
        {
            sb.AppendLine("## Text just before the passage (context only, do not repeat)");
            sb.AppendLine();
            sb.AppendLine(_before.TrimEnd());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_after))
        {
            sb.AppendLine("## Text just after the passage (context only, do not repeat)");
            sb.AppendLine();
            sb.AppendLine(_after.TrimStart());
            sb.AppendLine();
        }
    }

    private void AppendGuidance(StringBuilder sb)
    {
        if (string.IsNullOrWhiteSpace(_guidanceContext))
        {
            return;
        }

        sb.AppendLine("## Folio guidance (the moral compass always applies)");
        sb.AppendLine();
        sb.AppendLine(_guidanceContext);
        sb.AppendLine();
    }

    private Task<string> CompleteAsync(
        RedTeamSpeaker model,
        string system,
        string user,
        CancellationToken cancellationToken,
        SelectionAssistAction action = SelectionAssistAction.Edit)
    {
        if (!model.IsModelSpeaker())
        {
            throw new ArgumentOutOfRangeException(nameof(model));
        }

        if (model == RedTeamSpeaker.ModelC && !_settings.ModelCEnabled)
        {
            throw new InvalidOperationException("Enable Model C under Edit → Settings… to use that slot.");
        }

        ModelSlot slot = model.SlotOf();
        AiActivity activity = action switch
        {
            SelectionAssistAction.Research => AiActivity.Research,
            SelectionAssistAction.RedTeam => AiActivity.CheckAndCritique,
            _ => AiActivity.Write,
        };
        IAiClient client = SlotClient.Create(_settings, slot, activity, _legacyFactory);
        return client.CompleteAsync(system + " " + PromptContextPacker.SourceNotice, user, cancellationToken);
    }
}
