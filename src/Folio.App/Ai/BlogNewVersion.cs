using System.Text;
using System.Text.RegularExpressions;
using Folio.App.Library;

namespace Folio.App.Ai;

/// <summary>A complete new version of the article. It is returned, not applied.</summary>
/// <param name="Basis">The text of the author that it was made from.</param>
/// <param name="Report">What the writer says that it did.</param>
/// <param name="Warnings">What Folio itself noticed when it compared the version with the material.</param>
/// <param name="Questions">What only the author can answer.</param>
/// <param name="Solved">Points that the writer says this version solves.</param>
public sealed record BlogVersion(
    string Article,
    string Basis,
    string Report,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Questions,
    IReadOnlyList<OpenPoint> Solved,
    string ModelLabel,
    DateTimeOffset At);

/// <summary>The whole article once more: the current text, with everything that the checks and the author said about it.</summary>
public sealed partial class BlogPostService
{
    private BlogVersion? _lastVersion;

    /// <summary>It cost time and money, so the notes and the copy for a crash keep it.</summary>
    private void AppendUnusedVersion(StringBuilder sb)
    {
        if (_lastVersion is { } version && !LibraryContentIdentity.SameContent(version.Article, Draft))
        {
            sb.AppendLine($"## New version of {version.At:yyyy-MM-dd HH:mm} by {version.ModelLabel}, not the current article");
            sb.AppendLine();
            sb.AppendLine(version.Article);
            sb.AppendLine();
        }
    }

    public bool IsOutdated(BlogCheckReport report) => !LibraryContentIdentity.SameContent(report.CheckedText, Draft);

    /// <summary>An accepted change can be undone or edited later. The article shows which ones still count.</summary>
    public bool IsInArticle(BlogChange change) =>
        change.State == BlogChangeState.Accepted &&
        (change.New.Length > 0
            ? PassageFinder.Contains(Draft ?? string.Empty, change.New)
            : !PassageFinder.Contains(Draft ?? string.Empty, change.Old));

    /// <summary>Asks the writer for a complete new version of the current text. The caller shows it; nothing is replaced.</summary>
    public async Task<BlogVersion> WriteNewVersionAsync(CancellationToken cancellationToken = default)
    {
        string draft = Draft ?? string.Empty;
        if (string.IsNullOrWhiteSpace(draft))
        {
            throw new InvalidOperationException("There is no text to rewrite yet. Write something in the article first.");
        }

        // The answer names them by their place in this list, and the list can change while the writer works.
        SyncPoints();
        List<OpenPoint> points = [.. _points];
        string reply = await CompleteAsync(
            _pair.Primary,
            AiActivity.Write,
            BuildSystem("You write a finished version of a personal blog article in the author's voice. The author compares it and decides."),
            BuildNewVersionUserPrompt(),
            cancellationToken);
        var (text, report) = BlogReplyParser.NewVersion(reply);
        const string stays = "Your text did not change. ";
        if (text is null)
        {
            throw new InvalidOperationException(
                "The new version stops before the end. " + stays +
                "Try again, choose another writer under Models, or raise Max output tokens in Settings.");
        }

        if (text.Length < draft.Trim().Length / 4)
        {
            throw new InvalidOperationException(
                "The model gave no complete article. " + stays + "Try again, or choose another writer under Models. It said:\n\n" +
                (text.Length > 600 ? text[..600] + "…" : text));
        }

        string article = ResearchProvenance.RedactUnlistedUrls(text, AllowedUrls(), out var unlisted);
        _omittedUrls.AddRange(unlisted);
        List<OpenPoint> solved = BlogReplyParser.SolvedPoints(reply)
            .Where(n => n >= 1 && n <= points.Count).Select(n => points[n - 1]).Distinct().ToList();
        return _lastVersion = new BlogVersion(
            article,
            draft,
            report,
            NewVersionWarnings(article, draft, unlisted),
            BlogReplyParser.Questions(article),
            solved,
            ModelALabel,
            DateTimeOffset.Now);
    }

    internal string BuildNewVersionUserPrompt()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Write a complete new version of the article below. The current draft holds the author's own edits, so it is the starting point.");
        sb.AppendLine();
        AppendCoreSections(sb, includeDocument: !_documentIsDraft);
        AppendDraft(sb);
        AppendPoints(sb);
        AppendAllDecisions(sb);
        sb.AppendLine("## Discussion with the author");
        sb.AppendLine(TranscriptWithin(_settings.InputLimitForPair(_pair) / 4));
        sb.AppendLine();
        sb.AppendLine("## How to write the new version");
        sb.AppendLine("- Return a finished article: a title, an opening, a line of thought that holds, and an ending. No placeholders and no comments in the text.");
        sb.AppendLine("- Write in the language of the current draft. Follow the voice profile and MORAL.md; MORAL.md goes first.");
        sb.AppendLine("- Keep the views, stories, jokes, and wording of the author where nothing asks for a change. Do not make the text smoother or more general.");
        sb.AppendLine("- Solve the open points. A remark can be wrong, or about text that changed since: judge it against the current draft.");
        sb.AppendLine("- Keep the changes that the author accepted. Do not bring back what the author rejected, and leave alone what the author set aside.");
        sb.AppendLine("- What the author says in the discussion, the brief, and the examples is material. Work each answer into the text where it belongs.");
        sb.AppendLine("- The draft can end with questions for the author. Remove each question that is answered, and remove the section when none are left.");
        sb.AppendLine("  Keep a question that only the author can answer and that is not answered. Add one there when the text needs something that only the author knows.");
        sb.AppendLine("- Invent no fact, number, experience, quote, or address. When no text here supports a claim, make it more careful or leave it out.");
        sb.AppendLine("- Link only URLs that stand in this prompt. Keep the links of the draft, unless the claim that they support is gone.");
        sb.AppendLine("- " + LookBeforeAsking);
        sb.AppendLine();
        sb.AppendLine("Return this form, and nothing else:");
        sb.AppendLine("<article>");
        sb.AppendLine("the whole article in Markdown, from the title to the end");
        sb.AppendLine("</article>");
        sb.AppendLine("<report>");
        sb.AppendLine("for the author, in the language of the draft, in short lines: what you changed and why, and which open points you did not solve and why");
        sb.AppendLine("</report>");
        sb.AppendLine("<solved>only the ids of the open points that this version really solves, such as P1, P4; empty when there are none</solved>");
        return PromptContextPacker.AppendOptionalSections(
            sb.ToString(),
            FitOptionalDigest(_libraryContext),
            FitOptionalDigest(_webSearchContext),
            FitOptionalDigest(_memoryContext),
            GuidanceForFollowUp(),
            FitSessionSources(_sessionSourcesContext),
            FitOptionalDigest(_furtherReadingContext));
    }

    private void AppendAllDecisions(StringBuilder sb)
    {
        void Add(string title, IEnumerable<BlogChange> changes)
        {
            List<string> lines = changes.TakeLast(40).Select(c =>
                $"- \"{OneLine(c.Old)}\" to {(c.New.Length == 0 ? "nothing: it was removed" : $"\"{OneLine(c.New)}\"")}").Distinct().ToList();
            if (lines.Count > 0)
            {
                sb.AppendLine(title);
                lines.ForEach(line => sb.AppendLine(line));
                sb.AppendLine();
            }
        }

        // A proposal that belongs to a point is listed with that point.
        Add("## Changes that the author accepted", _changes.Where(IsInArticle));
        Add("## Changes that the author rejected", _changes.Where(c => c.State == BlogChangeState.Rejected));
        Add("## Proposals that the author has not decided about", _changes.Where(c => c.State == BlogChangeState.Open && c.Point is null));
    }

    /// <summary>The words of the author go first when the discussion is too long; then the newest answers.</summary>
    private string TranscriptWithin(int room)
    {
        var kept = new HashSet<RedTeamTurn>(ReferenceEqualityComparer.Instance);
        foreach (RedTeamTurn turn in _turns.AsEnumerable().Reverse().OrderByDescending(t => t.Speaker == RedTeamSpeaker.User))
        {
            if (turn.Text.Length + 50 <= room)
            {
                kept.Add(turn);
                room -= turn.Text.Length + 50;
            }
        }

        var sb = new StringBuilder();
        if (kept.Count < _turns.Count)
        {
            sb.AppendLine($"({_turns.Count - kept.Count} turns left out because of their length)");
        }

        foreach (RedTeamTurn turn in _turns.Where(kept.Contains))
        {
            sb.AppendLine($"### {(turn.Speaker == RedTeamSpeaker.User ? "The author" : turn.Label)}");
            sb.AppendLine(turn.Text.Trim());
            sb.AppendLine();
        }

        return _turns.Count == 0 ? "(empty)" : sb.ToString().TrimEnd();
    }

    /// <summary>Quotes, numbers, and links are where an invention does the most harm, and Folio can compare them itself.</summary>
    private IReadOnlyList<string> NewVersionWarnings(string article, string draft, IReadOnlyList<string> unlisted)
    {
        string material = string.Join(
            "\n",
            [
                draft, _documentMarkdown, _brief, _authorExamples, _libraryContext, _webSearchContext, _memoryContext, _guidanceContext,
                _sessionSourcesContext, _furtherReadingContext,
                .. _turns.Select(t => t.Text),
                .. _reports.Values.SelectMany(r => r.Findings).Select(f => f.BasisQuote),
                .. _points.SelectMany(p => p.Help?.Solutions ?? []).Select(s => s.Support?.Text ?? string.Empty),
                .. _points.Select(p => p.Answer + "\n" + p.SourceQuote),
            ]);
        var warnings = new List<string>();
        void Warn(string text, IEnumerable<string> items)
        {
            List<string> found = items.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (found.Count > 0)
            {
                warnings.Add(text + string.Join("; ", found.Take(8)) + (found.Count > 8 ? $"; and {found.Count - 8} more" : string.Empty));
            }
        }

        string words = Address.Replace(article, " ");
        HashSet<string> numbers = Number.Matches(material).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        Warn("Quotes that Folio cannot find in your text or sources: ",
            Quoted.Matches(words).Select(m => m.Groups[1].Value)
                .Where(q => !PassageFinder.Contains(material, q)).Select(q => $"\u201C{OneLine(q)}\u201D"));
        Warn("Numbers that are not in your text or sources: ",
            Number.Matches(words).Select(m => m.Value).Where(n => !numbers.Contains(n)));
        Warn("Links from your text that are gone: ",
            ResearchProvenance.ExtractUrls(draft).Except(ResearchProvenance.ExtractUrls(article), StringComparer.OrdinalIgnoreCase));
        Warn("Addresses that no source contains. Folio left them out: ", unlisted);
        return warnings;
    }

    private static readonly Regex Address = new(@"https?://[^\s)\]>]+", RegexOptions.IgnoreCase);
    private static readonly Regex Number = new(@"(?<![\p{L}\p{N}])\d+(?:[.,:]\d+)+|(?<![\p{L}\p{N}])\d{2,}");
    private static readonly Regex Quoted = new(@"[""\u201C\u201E]([^""\u201C\u201D\u201E\r\n]{20,})[""\u201D\u201C]");
}
