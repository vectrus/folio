using System.Text;

namespace Folio.App.Science;

/// <param name="Start">Position of the claim in the checked text.</param>
public sealed record ScienceCheckRow(string Claim, string LocalResult, ScienceCheckStatus Status, string Note, int Start);

public sealed record ScienceUncheckedPassage(string Passage, string Reason, int Start);

/// <summary>The result of one local check. No model and no web search took part in it.</summary>
public sealed record ScienceCheckReport
{
    public const int MaxUncheckedListed = 40;

    public required string Document { get; init; }
    public required string Scope { get; init; }
    public required string PackLabel { get; init; }
    public IReadOnlyList<ScienceCheckRow> Rows { get; init; } = [];
    public IReadOnlyList<ScienceHit> Lookups { get; init; } = [];
    public IReadOnlyList<ScienceUncheckedPassage> Unchecked { get; init; } = [];

    /// <summary>Characters at the end of the text that were not read.</summary>
    public int UnreadCharacters { get; init; }

    /// <summary>Everything a person may want to research: passages without a check, and unknown formulas.</summary>
    public IReadOnlyList<string> OpenClaims => Rows
        .Where(r => r.Status is ScienceCheckStatus.UnknownConstantOrFormula or ScienceCheckStatus.NotCheckedLocally)
        .Select(r => (r.Start, Text: r.Claim))
        .Concat(Unchecked.Select(u => (u.Start, Text: u.Passage)))
        .OrderBy(c => c.Start)
        .Select(c => c.Text)
        .ToList();

    public string Summary
    {
        get
        {
            var parts = Rows
                .GroupBy(r => r.Status)
                .OrderBy(g => g.Key)
                .Select(g => $"{g.Count()} {g.Key.Label()}")
                .ToList();
            if (Unchecked.Count > 0)
            {
                parts.Add($"{Unchecked.Count} not checked locally");
            }

            return parts.Count == 0 ? "Nothing to check in this text." : string.Join(", ", parts) + ".";
        }
    }

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Local science check").AppendLine();
        sb.AppendLine($"- Document: {Line(Document)}");
        sb.AppendLine($"- Selection or scope: {Line(Scope)}");
        sb.AppendLine($"- Pack: {PackLabel}");
        sb.AppendLine("- Engine: local");
        sb.AppendLine("- Model tokens: 0");
        sb.AppendLine("- Limit: a numerical check is not a proof, and a catalog value is not a measurement in this document");
        if (UnreadCharacters > 0)
        {
            sb.AppendLine($"- Not read: the last {UnreadCharacters} characters. Check them as a separate selection");
        }

        sb.AppendLine().AppendLine("## Checked").AppendLine();
        if (Rows.Count == 0)
        {
            sb.AppendLine("No claim here could be checked locally.");
        }
        else
        {
            bool notes = Rows.Any(r => r.Note.Length > 0);
            sb.AppendLine("| Claim | Local result | Status |" + (notes ? " Note |" : string.Empty));
            sb.AppendLine("|---|---|---|" + (notes ? "---|" : string.Empty));
            foreach (var row in Rows)
            {
                sb.Append($"| {Cell(row.Claim)} | {Cell(row.LocalResult)} | {row.Status.Label()} |");
                sb.AppendLine(notes ? $" {Cell(row.Note)} |" : string.Empty);
            }
        }

        sb.AppendLine().AppendLine("## Lookups").AppendLine();
        if (Lookups.Count == 0)
        {
            sb.AppendLine("No catalog entry was used.");
        }

        foreach (var hit in Lookups)
        {
            sb.AppendLine($"- {hit.Name} ({hit.Kind}): {Plain(hit.Statement).TrimEnd('.')}. Source: [{hit.Source.Title}]({hit.Source.Url}), retrieved {hit.Source.Retrieved}");
        }

        sb.AppendLine().AppendLine("## Not checked locally").AppendLine();
        if (Unchecked.Count == 0)
        {
            sb.AppendLine("Every sentence with a claim had at least one part checked.");
        }

        foreach (var passage in Unchecked.Take(MaxUncheckedListed))
        {
            sb.AppendLine($"- \"{Plain(passage.Passage)}\": {passage.Reason}");
        }

        if (Unchecked.Count > MaxUncheckedListed)
        {
            sb.AppendLine($"- {Unchecked.Count - MaxUncheckedListed} more passages are not listed here.");
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static string Line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Keeps * and _ from turning into emphasis.</summary>
    private static string Plain(string text) => Line(text).Replace("*", "\\*").Replace("_", "\\_");

    private static string Cell(string text) => Plain(text).Replace("|", "\\|");
}
