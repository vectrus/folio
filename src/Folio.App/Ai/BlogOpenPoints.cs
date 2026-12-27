using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Folio.App.Ai;

public enum OpenPointKind
{
    /// <summary>A remark from a check.</summary>
    Remark,

    /// <summary>A question that the draft asks its author.</summary>
    Question,

    /// <summary>Added by the person.</summary>
    Own,
}

public enum OpenPointState
{
    Open,
    Solved,
    Answered,
    SetAside,
}

/// <summary>Something that the article still needs. It is saved with the article, so it holds plain text only.</summary>
public sealed class OpenPoint
{
    public OpenPointKind Kind { get; set; }
    public BlogCheckKind? Check { get; set; }

    /// <summary>The words in the article. Empty when the point is about the whole text.</summary>
    public string Passage { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>What a remark rests on.</summary>
    public string Basis { get; set; } = string.Empty;
    public string? Suggestion { get; set; }
    public OpenPointState State { get; set; }

    /// <summary>How the point ended, in a few words.</summary>
    public string Outcome { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;

    /// <summary>The words that a change replaced, and the text that came there. When the old words are back, the point is open again.</summary>
    public string? Was { get; set; }
    public string? Became { get; set; }
    public string? SourceTitle { get; set; }
    public string? SourceUrl { get; set; }
    public string? SourceQuote { get; set; }

    [JsonIgnore]
    public BlogFinding? Finding { get; set; }

    [JsonIgnore]
    public BlogHelp? Help { get; set; }

    [JsonIgnore]
    public BlogChange? Suggested { get; set; }

    /// <summary>A new version dropped this question without an answer. It stays open until the person decides.</summary>
    public bool Dropped { get; set; }

    [JsonIgnore]
    public string Label => Kind switch
    {
        OpenPointKind.Question => "Question from the draft",
        OpenPointKind.Own => "Your own point",
        _ => "Remark: " + (Check is { } check ? BlogPostService.CheckName(check) : "check"),
    };

    /// <summary>The form in which the writer gets it.</summary>
    public BlogFinding AsFinding() => Finding ?? new BlogFinding(
        Passage,
        Text,
        Basis.Length > 0 ? Basis : Kind == OpenPointKind.Question ? "The draft asks its author this" : "The author added this point",
        string.Empty,
        Suggestion,
        Passage.Length > 0,
        string.Empty);
}

/// <summary>The points that are still open, and how each one ended.</summary>
public sealed partial class BlogPostService
{
    private const string UndoneOutcome = "Open again: the old words are in the article.";
    private const string NotReported = "The check did not report this again. A check can miss things.";
    private readonly List<OpenPoint> _points = [];

    public IReadOnlyList<OpenPoint> Points => _points;

    public IEnumerable<OpenPoint> OpenPoints => _points.Where(p => p.State == OpenPointState.Open);

    public OpenPoint? PointOf(BlogFinding finding) => _points.FirstOrDefault(p => ReferenceEquals(p.Finding, finding));

    /// <summary>Points that were saved with the article.</summary>
    public void Restore(IEnumerable<OpenPoint> points) => _points.AddRange(points);

    public OpenPoint AddPoint(string text, string passage)
    {
        var point = new OpenPoint { Kind = OpenPointKind.Own, Text = text.Trim(), Passage = passage.Trim() };
        _points.Add(point);
        return point;
    }

    /// <summary>The author does not agree with a remark, so nothing acts on it any more.</summary>
    public void Dismiss(BlogFinding finding)
    {
        if (PointOf(finding) is { } point)
        {
            Decide(point, OpenPointState.SetAside, "You set this aside.");
        }
    }

    private static void End(OpenPoint point, OpenPointState state, string outcome)
    {
        point.State = state;
        point.Outcome = outcome;
    }

    /// <summary>The person says how a point ends. No change in the text can open it again.</summary>
    public static void Decide(OpenPoint point, OpenPointState state, string outcome)
    {
        End(point, state, outcome);
        point.Was = point.Became = point.SourceTitle = point.SourceUrl = point.SourceQuote = null;
    }

    public static void Reopen(OpenPoint point) => Decide(point, OpenPointState.Open, string.Empty);

    /// <summary>An accepted change ends the point that it was made for.</summary>
    public void Settle(BlogChange change)
    {
        if (change.Point is not { } point)
        {
            return;
        }

        point.Was = change.Old;
        point.Became = change.New;
        BlogSolution? solution = point.Help?.Solutions.FirstOrDefault(s => s.Change == change);
        // Another version of a solution can drop the claim, but its source still belongs to the point.
        point.SourceTitle = solution?.Support?.Title;
        point.SourceUrl = solution?.Support?.Url;
        point.SourceQuote = solution is { Warning.Length: 0 } ? solution.Quote : null;
        End(point, OpenPointState.Solved, change.New.Length == 0 ? "You removed the passage." : "You accepted a change.");
    }

    /// <summary>The change for the suggestion of a remark. Every card uses the same one.</summary>
    public BlogChange SuggestionOf(OpenPoint point)
    {
        if (point.Suggested is null)
        {
            point.Suggested = Propose(point.Passage, point.Suggestion!, string.Empty, CheckerLabel);
            point.Suggested.Point = point;
        }

        return point.Suggested;
    }

    /// <summary>
    /// A check that ran again gives new remarks. What the person decided stays decided, and an open remark that
    /// does not come back counts as solved.
    /// </summary>
    private void TakeOver(BlogCheckReport report)
    {
        if (report.Status is not (BlogCheckStatus.Findings or BlogCheckStatus.NoFindings))
        {
            return;
        }

        List<OpenPoint> before = _points.Where(p => p.Kind == OpenPointKind.Remark && p.Check == report.Kind).ToList();
        foreach (OpenPoint point in before.Where(p => p.State == OpenPointState.Open))
        {
            End(point, OpenPointState.Solved, NotReported);
        }

        foreach (BlogFinding finding in report.Findings)
        {
            string basis = finding.BasisTitle + (finding.BasisQuote.Length > 0 ? $": \u201C{OneLine(finding.BasisQuote)}\u201D" : string.Empty);
            OpenPoint? known = before.FirstOrDefault(p => p.Passage == finding.Passage &&
                                                          (p.Passage.Length > 0 || p.Text == finding.Problem) &&
                                                          (p.State is OpenPointState.SetAside or OpenPointState.Answered || p.Outcome == NotReported));
            if (known is null)
            {
                known = new OpenPoint { Kind = OpenPointKind.Remark, Check = report.Kind };
                _points.Add(known);
            }
            else
            {
                before.Remove(known);
                if (known.State == OpenPointState.Solved)
                {
                    Reopen(known);
                }
            }

            known.Finding = finding;
            known.Suggested = null;
            known.Passage = finding.Passage;
            known.Text = finding.Problem;
            known.Basis = basis;
            known.Suggestion = finding.Suggestion;
        }
    }

    /// <summary>Brings the points in line with the text: new questions, removed questions, and changes that were undone.</summary>
    public void SyncPoints()
    {
        string draft = Draft ?? string.Empty;
        IReadOnlyList<string> questions = BlogReplyParser.Questions(draft);
        foreach (string question in questions.Where(q => !_points.Any(p => p.Kind == OpenPointKind.Question && p.Text == q)))
        {
            _points.Add(new OpenPoint { Kind = OpenPointKind.Question, Text = question });
        }

        foreach (OpenPoint point in _points)
        {
            if (point is { Kind: OpenPointKind.Question, State: OpenPointState.Open, Dropped: false } && !questions.Contains(point.Text))
            {
                End(point, OpenPointState.Solved, QuestionGone);
            }
            else if (point.Kind == OpenPointKind.Question && point.Outcome == QuestionGone && questions.Contains(point.Text))
            {
                Reopen(point);
            }
            else if (point is { State: OpenPointState.Solved, Was: { Length: > 0 } was, Became: { } became } &&
                     PassageFinder.Contains(draft, was) && !StillHas(draft, was, became))
            {
                Reopen(point);
                point.Outcome = UndoneOutcome;
            }
        }
    }

    private const string QuestionGone = "The question is no longer in the article.";

    /// <summary>An accepted text that the person edited a little is still there. After an undo, its new words are gone.</summary>
    private static bool StillHas(string draft, string was, string became)
    {
        static HashSet<string> Pairs(string text)
        {
            string[] words = Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).ToArray();
            return words.Zip(words.Skip(1), (first, second) => first + " " + second).ToHashSet(StringComparer.Ordinal);
        }

        HashSet<string> added = Pairs(became);
        added.ExceptWith(Pairs(was));
        HashSet<string> present = Pairs(draft);
        return added.Count > 0 && added.Count(present.Contains) * 2 >= added.Count;
    }

    /// <summary>Points that this version leaves open, as far as Folio can see.</summary>
    public IReadOnlyList<OpenPoint> OpenAfter(BlogVersion version) => OpenPoints.Where(p => !IsSolvedBy(p, version)).ToList();

    private static bool IsSolvedBy(OpenPoint point, BlogVersion version) =>
        version.Solved.Contains(point) &&
        (point.Passage.Length == 0 || !PassageFinder.Contains(version.Article, point.Passage)) &&
        !version.Questions.Contains(point.Text);

    /// <summary>What the writer said that its version solves, once that version is in the article.</summary>
    public void SettleByVersion(BlogVersion version)
    {
        // A question in other words is a new point, and then the old one would be there twice.
        bool asksElse = version.Questions.Any(q => !_points.Any(p => p.Text == q));
        foreach (OpenPoint point in OpenPoints.ToList())
        {
            if (IsSolvedBy(point, version))
            {
                End(point, OpenPointState.Solved, VersionOutcome);
            }
            else if (point.Kind == OpenPointKind.Question && !version.Questions.Contains(point.Text) && !asksElse)
            {
                point.Dropped = true;
            }
        }
    }

    public void ReopenAfterVersion()
    {
        foreach (OpenPoint point in _points)
        {
            point.Dropped = false;
            if (point.Outcome == VersionOutcome)
            {
                Reopen(point);
            }
        }
    }

    private const string VersionOutcome = "The writer says that the new version solves this. Look at it yourself, or run the check again.";

    private void AppendPoints(StringBuilder sb)
    {
        sb.AppendLine("## Open points");
        List<OpenPoint> open = OpenPoints.ToList();
        if (open.Count == 0)
        {
            sb.AppendLine("(none)");
        }

        foreach (OpenPoint point in open)
        {
            sb.AppendLine($"### {PointId(point)}: {point.Label}{(IsStale(point) ? " (this check read an older version of the text)" : string.Empty)}");
            AppendRemark(sb, point);
        }

        sb.AppendLine();
        List<OpenPoint> done = _points.Where(p => p.State is OpenPointState.Solved or OpenPointState.Answered &&
                                                  (p.Answer.Length > 0 || p.Became is not null)).ToList();
        if (done.Count > 0)
        {
            sb.AppendLine("## Points that the author solved or answered");
            sb.AppendLine("Keep these solutions, and keep their sources linked. Work each answer into the text where it belongs, if it is not there yet.");
            foreach (OpenPoint point in done.TakeLast(60))
            {
                sb.AppendLine("- " + OneLine(point.Text));
                if (point.Answer.Length > 0)
                {
                    sb.AppendLine("  - The author says: " + OneLine(point.Answer));
                }

                if (point.Became is { Length: > 0 } became)
                {
                    sb.AppendLine("  - In the text: " + OneLine(became));
                }

                if (point.SourceTitle is not null)
                {
                    sb.AppendLine($"  - Source: {point.SourceTitle} {point.SourceUrl}{(string.IsNullOrEmpty(point.SourceQuote) ? string.Empty : $": \"{OneLine(point.SourceQuote)}\"")}");
                }
            }

            sb.AppendLine();
        }

        List<OpenPoint> aside = _points.Where(p => p.State == OpenPointState.SetAside).ToList();
        if (aside.Count > 0)
        {
            sb.AppendLine("## Points that the author set aside");
            sb.AppendLine("The author does not want these. Do not act on them.");
            foreach (OpenPoint point in aside.TakeLast(30))
            {
                sb.AppendLine($"- {(point.Passage.Length > 0 ? $"\"{OneLine(point.Passage)}\": " : string.Empty)}{OneLine(point.Text)}");
            }

            sb.AppendLine();
        }
    }

    private string PointId(OpenPoint point) => "P" + (_points.IndexOf(point) + 1);

    private bool IsStale(OpenPoint point) =>
        point.Kind == OpenPointKind.Remark &&
        (point.Check is not { } check || !_reports.TryGetValue(check, out BlogCheckReport? report) || IsOutdated(report));

    private void AppendRemark(StringBuilder sb, OpenPoint point)
    {
        BlogFinding finding = point.AsFinding();
        if (finding.Passage.Length > 0)
        {
            sb.AppendLine($"- Passage: \"{OneLine(finding.Passage)}\"" +
                          (PassageFinder.Contains(Draft!, finding.Passage) ? string.Empty : " (these words are not in the current draft)"));
        }

        sb.AppendLine("- " + OneLine(finding.Problem));
        sb.AppendLine("- Based on: " + finding.BasisTitle + (finding.BasisQuote.Length > 0 ? $": \"{OneLine(finding.BasisQuote)}\"" : string.Empty));
        if (finding.BasisWarning.Length > 0)
        {
            sb.AppendLine("- Careful: " + finding.BasisWarning);
        }

        if (finding.Suggestion is { } suggestion)
        {
            sb.AppendLine("- Suggestion: " + OneLine(suggestion));
        }

        if (point.Help is not { } help)
        {
            return;
        }

        if (help.Answer.Length > 0)
        {
            sb.AppendLine("- Help that the author asked for: " + OneLine(help.Answer));
        }

        foreach (BlogSolution solution in help.Solutions.Where(s => s.Change.State != BlogChangeState.Rejected))
        {
            sb.AppendLine("- Possible solution: " + (solution.Change.New.Length == 0 ? "(remove it)" : OneLine(solution.Change.New)));
            if (solution is { Support: { } support, Warning.Length: 0 })
            {
                sb.AppendLine($"  Source found: {support.Title}{(support.Url is { } url ? " " + url : string.Empty)}: \"{OneLine(solution.Quote)}\"");
            }
        }
    }

    private void AppendPointNotes(StringBuilder sb)
    {
        if (_points.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Points");
        sb.AppendLine();
        foreach (OpenPoint point in _points)
        {
            string state = point.State switch { OpenPointState.SetAside => "Set aside", _ => point.State.ToString() };
            sb.AppendLine($"- {state}: {(point.Passage.Length > 0 ? $"\"{OneLine(point.Passage)}\": " : string.Empty)}{OneLine(point.Text)}");
            if (point.Answer.Length > 0)
            {
                sb.AppendLine("  - Answer: " + OneLine(point.Answer));
            }

            if (point.SourceTitle is not null)
            {
                sb.AppendLine($"  - Source: {point.SourceTitle} {point.SourceUrl}".TrimEnd());
            }
        }

        sb.AppendLine();
    }

    /// <summary>Search words leave this computer, so an address or a number of a person stays behind.</summary>
    internal static string WithoutPrivateDetails(string words)
    {
        string clean = Regex.Replace(words, @"\S+@\S+", " ");
        clean = Regex.Replace(clean, @"\+?\d[\d\s()\-]{7,}\d", " ");
        clean = Regex.Replace(clean, @"\b\d{4}\s?[A-Z]{2}\b", " ");
        return OneLine(clean);
    }
}
