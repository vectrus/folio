namespace Folio.App.Library;

/// <summary>
/// Cheap local match of a document subject against stored Folio skills.
/// Strong matches are reused. Unknown or mixed subjects wait for generation.
/// </summary>
public static class FolioSkillRouter
{
    public const int DocumentHeadChars = 1_600;
    public const double StrongScore = 2.0;
    public const double MixedRatio = 0.75;

    public static FolioSkillRouteResult Match(
        IReadOnlyList<FolioSkill> skills,
        string? documentTitle,
        string? documentMarkdown,
        IReadOnlyList<string>? extraTerms = null)
    {
        ArgumentNullException.ThrowIfNull(skills);

        FolioSkill fallback = skills.FirstOrDefault(s =>
                                   string.Equals(s.Id, FolioSkillDefaults.GeneralFactsId, StringComparison.OrdinalIgnoreCase))
                               ?? FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId)
                               ?? throw new InvalidOperationException("general-facts skill is missing.");

        string title = documentTitle?.Trim() ?? string.Empty;
        string head = Head(documentMarkdown);
        string haystack = (title + "\n" + head).ToLowerInvariant();
        var terms = CollectTerms(title, head, extraTerms);

        var scored = new List<(FolioSkill Skill, double Score)>();
        foreach (FolioSkill skill in skills)
        {
            if (string.Equals(skill.Id, FolioSkillDefaults.GeneralFactsId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scored.Add((skill, Score(skill, haystack, title.ToLowerInvariant(), terms)));
        }

        scored.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (scored.Count == 0 || scored[0].Score < StrongScore)
        {
            return new FolioSkillRouteResult(
                MatchedSkill: null,
                fallback,
                StrongMatch: false,
                MixedSubjects: false,
                Score: scored.Count == 0 ? 0 : scored[0].Score,
                Reason: "No stored Folio skill fits this subject strongly enough.");
        }

        bool mixed = scored.Count > 1
                     && scored[1].Score >= StrongScore
                     && scored[1].Score >= scored[0].Score * MixedRatio
                     && !string.Equals(scored[0].Skill.Id, scored[1].Skill.Id, StringComparison.OrdinalIgnoreCase);

        if (mixed)
        {
            return new FolioSkillRouteResult(
                MatchedSkill: null,
                fallback,
                StrongMatch: false,
                MixedSubjects: true,
                Score: scored[0].Score,
                Reason: $"Mixed subjects: {scored[0].Skill.Title} and {scored[1].Skill.Title} both match.");
        }

        return new FolioSkillRouteResult(
            scored[0].Skill,
            fallback,
            StrongMatch: true,
            MixedSubjects: false,
            Score: scored[0].Score,
            Reason: $"Matched stored skill {scored[0].Skill.DisplayLabel}.");
    }

    public static IReadOnlyList<string> CollectMemoryTerms(string? queryText)
    {
        var tf = GeometricMemoryMath.BuildTermFrequency(queryText, title: null);
        return GeometricMemoryMath.TopConcepts(tf, 12);
    }

    private static double Score(
        FolioSkill skill,
        string haystack,
        string title,
        HashSet<string> terms)
    {
        double score = 0;
        if (ContainsToken(title, skill.Id.Replace('-', ' ')) || ContainsToken(haystack, skill.Id.Replace('-', ' ')))
        {
            score += 2.0;
        }

        if (!string.IsNullOrWhiteSpace(skill.Title) && ContainsToken(title, skill.Title))
        {
            score += 2.0;
        }

        foreach (string subject in skill.Subjects)
        {
            if (string.IsNullOrWhiteSpace(subject) || subject.Length < 3)
            {
                continue;
            }

            bool inTitle = ContainsToken(title, subject);
            bool inDoc = ContainsToken(haystack, subject) || terms.Contains(subject);
            if (inTitle)
            {
                score += 1.6;
            }
            else if (inDoc)
            {
                score += 1.0;
            }
        }

        return score;
    }

    private static HashSet<string> CollectTerms(string title, string head, IReadOnlyList<string>? extraTerms)
    {
        var tf = GeometricMemoryMath.BuildTermFrequency(head, title);
        var terms = new HashSet<string>(GeometricMemoryMath.TopConcepts(tf, 20), StringComparer.OrdinalIgnoreCase);
        if (extraTerms is not null)
        {
            foreach (string term in extraTerms)
            {
                if (!string.IsNullOrWhiteSpace(term))
                {
                    terms.Add(term.Trim().ToLowerInvariant());
                }
            }
        }

        return terms;
    }

    private static bool ContainsToken(string haystack, string token)
    {
        if (string.IsNullOrWhiteSpace(haystack) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        string needle = token.Trim().ToLowerInvariant();
        int index = 0;
        while (index < haystack.Length)
        {
            int found = haystack.IndexOf(needle, index, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            bool leftOk = found == 0 || !char.IsLetterOrDigit(haystack[found - 1]);
            int end = found + needle.Length;
            bool rightOk = end >= haystack.Length || !char.IsLetterOrDigit(haystack[end]);
            if (leftOk && rightOk)
            {
                return true;
            }

            index = found + 1;
        }

        return false;
    }

    private static string Head(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        string text = markdown.Trim();
        return text.Length <= DocumentHeadChars ? text : text[..DocumentHeadChars];
    }
}
