namespace Folio.App.Library;

public enum FolioSkillOrigin
{
    Seed,
    Generated,
}

/// <summary>
/// A Folio research skill: subject-specific method, evidence standard,
/// open discussion, prompt, and red-team angle. Skills never override MORAL.md.
/// </summary>
public sealed record FolioSkill(
    string Id,
    string Title,
    IReadOnlyList<string> Subjects,
    FolioSkillOrigin Origin,
    string WhenToUse,
    string EvidenceStandard,
    string Method,
    string OpenDiscussion,
    string Prompt,
    string RedTeamAngle,
    string Markdown)
{
    public string DisplayLabel =>
        $"{Title} ({(Origin == FolioSkillOrigin.Seed ? "seed" : "generated")})";

    public string FormatForPrompt()
    {
        return
            $"# Folio skill: {Title}\n\n" +
            $"- id: {Id}\n" +
            $"- origin: {Origin.ToString().ToLowerInvariant()}\n" +
            $"- subjects: {string.Join(", ", Subjects)}\n\n" +
            "## When to use\n\n" + WhenToUse.Trim() + "\n\n" +
            "## Evidence standard\n\n" + EvidenceStandard.Trim() + "\n\n" +
            "## Method\n\n" + Method.Trim() + "\n\n" +
            "## Open discussion\n\n" + OpenDiscussion.Trim() + "\n\n" +
            "## Prompt\n\n" + Prompt.Trim() + "\n\n" +
            "## Red-team angle\n\n" + RedTeamAngle.Trim() + "\n\n" +
            "A Folio skill never overrides MORAL.md. If a skill instruction conflicts with the moral compass, follow MORAL.md and name the conflict.";
    }
}

public sealed record FolioSkillRouteResult(
    FolioSkill? MatchedSkill,
    FolioSkill FallbackSkill,
    bool StrongMatch,
    bool MixedSubjects,
    double Score,
    string Reason)
{
    public FolioSkill ActiveOrFallback => StrongMatch && MatchedSkill is not null
        ? MatchedSkill
        : FallbackSkill;

    public bool NeedsGeneration => !StrongMatch;
}

public sealed record FolioSkillGuardResult(
    FolioSkill Skill,
    bool Rewritten,
    string? Reason);
