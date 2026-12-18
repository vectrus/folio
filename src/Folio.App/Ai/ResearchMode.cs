namespace Folio.App.Ai;

/// <summary>
/// Named research modes. Models wait for a human start in every mode.
/// </summary>
public enum ResearchMode
{
    Research,
    GapMap,
    PriorArt,
    ContradictionHunt,
    Transfer,
    HypothesisSheet,
    Synthesis,
}

public static class ResearchModeInfo
{
    public const string EmptyFollowUpRefusal = "Type a research question or instruction first.";

    public static string DisplayName(ResearchMode mode) => mode switch
    {
        ResearchMode.GapMap => "Gap map",
        ResearchMode.PriorArt => "Prior art",
        ResearchMode.ContradictionHunt => "Contradiction hunt",
        ResearchMode.Transfer => "Cross-project transfer",
        ResearchMode.HypothesisSheet => "Hypothesis sheet",
        ResearchMode.Synthesis => "Synthesis draft",
        _ => "Research",
    };

    public static string WindowTitle(ResearchMode mode) => mode switch
    {
        ResearchMode.Research => "Research document",
        _ => DisplayName(mode),
    };

    public static string StartButtonLabel(ResearchMode mode) => mode switch
    {
        ResearchMode.Research => "Start research round",
        _ => "Start " + DisplayName(mode).ToLowerInvariant() + " round",
    };

    public static string NotesHeading(ResearchMode mode, string documentTitle) =>
        mode == ResearchMode.Research
            ? $"# Research notes: {documentTitle}"
            : $"# {DisplayName(mode)} notes: {documentTitle}";

    public static bool ShowsConstraintBrief(ResearchMode mode) =>
        mode is ResearchMode.GapMap or ResearchMode.Synthesis;

    public static bool ShowsAttachedNotes(ResearchMode mode) =>
        mode == ResearchMode.Synthesis;

    public static bool IsFollowUpEmpty(string? text) =>
        string.IsNullOrWhiteSpace(text);
}
