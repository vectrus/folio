using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// Keeps per-project <c>agent.json</c> and append-only <c>provenance.jsonl</c> in sync.
/// </summary>
public static class ProjectAgentSync
{
    public const int MaxBlurbChars = 160;
    public const int MaxRecentProvenance = 24;
    public const int MaxSummaryChars = 400;
    public const int MaxGoalChars = 240;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly JsonSerializerOptions JsonlOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string AgentJsonPath(string projectDirectory) =>
        Path.Combine(projectDirectory, "agent.json");

    public static string ProvenancePath(string projectDirectory) =>
        Path.Combine(projectDirectory, "provenance.jsonl");

    public static string MakeBlurb(string? markdown, int maxChars = MaxBlurbChars)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (string rawLine in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            line = Regex.Replace(line, @"^#{1,6}\s*", string.Empty);
            line = Regex.Replace(line, @"^\*\s+", string.Empty);
            line = Regex.Replace(line, @"^-\s+", string.Empty);
            line = line.Replace("**", string.Empty).Replace("`", string.Empty).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(line);
            if (sb.Length >= maxChars)
            {
                break;
            }
        }

        string text = sb.ToString().Trim();
        if (text.Length <= maxChars)
        {
            return text;
        }

        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    public static ProjectAgentManifest BuildManifest(
        LibraryProject project,
        IReadOnlyList<ProvenanceEvent>? recentProvenance = null)
    {
        var items = project.Items
            .OrderByDescending(i => i.CreatedUtc)
            .Select(i => new ProjectAgentItem
            {
                Id = i.Id,
                Title = i.Title,
                Kind = i.Kind,
                Chars = i.CharCount,
                File = i.FileName,
                Source = i.SourceHint,
                From = i.DerivedFromItemIds?.ToList() ?? new List<string>(),
                Blurb = i.Blurb ?? string.Empty,
                CreatedBy = i.CreatedBy,
                CreatedUtc = i.CreatedUtc,
                LinkedProjectId = i.LinkedProjectId,
                LinkedItemId = i.LinkedItemId,
            })
            .ToList();

        string summary = string.IsNullOrWhiteSpace(project.Summary)
            ? BuildDefaultSummary(project, items)
            : Truncate(project.Summary.Trim(), MaxSummaryChars);

        var focus = (project.FocusItemIds ?? new List<string>())
            .Where(id => items.Any(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (focus.Count == 0)
        {
            focus = SuggestFocusItemIds(items);
        }

        return new ProjectAgentManifest
        {
            SchemaVersion = 1,
            ProjectId = project.Id,
            Name = project.Name,
            Goal = Truncate(project.Goal?.Trim() ?? string.Empty, MaxGoalChars),
            Summary = summary,
            Status = string.IsNullOrWhiteSpace(project.Status) ? ProjectStatus.Active : project.Status,
            WorkspaceRoot = string.IsNullOrWhiteSpace(project.WorkspaceRootPath)
                ? null
                : project.WorkspaceRootPath,
            UpdatedUtc = project.UpdatedUtc == default ? DateTimeOffset.UtcNow : project.UpdatedUtc,
            NextActions = new List<string> { "continue-research", "red-team" },
            FocusItemIds = focus,
            Items = items,
            RecentProvenance = (recentProvenance ?? Array.Empty<ProvenanceEvent>())
                .TakeLast(MaxRecentProvenance)
                .ToList(),
        };
    }

    public static void WriteManifest(string projectDirectory, ProjectAgentManifest manifest)
    {
        Directory.CreateDirectory(projectDirectory);
        // Replaces the file instead of writing in it: Windows refuses to write in a hidden file.
        AtomicFile.WriteAllText(
            AgentJsonPath(projectDirectory),
            JsonSerializer.Serialize(manifest, JsonOptions));
    }

    public static ProjectAgentManifest? TryReadManifest(string projectDirectory)
    {
        try
        {
            string path = AgentJsonPath(projectDirectory);
            if (!File.Exists(path))
            {
                return null;
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ProjectAgentManifest>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void AppendProvenance(string projectDirectory, ProvenanceEvent evt)
    {
        Directory.CreateDirectory(projectDirectory);
        string line = JsonSerializer.Serialize(evt, JsonlOptions);
        File.AppendAllText(ProvenancePath(projectDirectory), line + Environment.NewLine);
    }

    public static IReadOnlyList<ProvenanceEvent> ReadRecentProvenance(
        string projectDirectory,
        int maxEvents = MaxRecentProvenance)
    {
        string path = ProvenancePath(projectDirectory);
        if (!File.Exists(path))
        {
            return Array.Empty<ProvenanceEvent>();
        }

        try
        {
            var events = new List<ProvenanceEvent>();
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var evt = JsonSerializer.Deserialize<ProvenanceEvent>(line, JsonlOptions);
                if (evt is not null)
                {
                    events.Add(evt);
                }
            }

            if (events.Count <= maxEvents)
            {
                return events;
            }

            return events.Skip(events.Count - maxEvents).ToList();
        }
        catch
        {
            return Array.Empty<ProvenanceEvent>();
        }
    }

    public static string FormatBriefMarkdown(ProjectAgentManifest manifest, int maxCharacters)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Agent brief: {manifest.Name}");
        sb.AppendLine();
        sb.AppendLine(manifest.ReadMeFirst);
        sb.AppendLine();
        sb.AppendLine($"- Status: {manifest.Status}");
        sb.AppendLine($"- Updated: {manifest.UpdatedUtc:yyyy-MM-dd HH:mm}Z");
        if (!string.IsNullOrWhiteSpace(manifest.WorkspaceRoot))
        {
            sb.AppendLine($"- Workspace: {manifest.WorkspaceRoot}");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Goal))
        {
            sb.AppendLine($"- Goal: {manifest.Goal}");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Summary))
        {
            sb.AppendLine($"- Summary: {manifest.Summary}");
        }

        sb.AppendLine($"- Next: {string.Join(", ", manifest.NextActions)}");
        sb.AppendLine();
        sb.AppendLine("## Index (open by id only if needed)");
        sb.AppendLine();

        var focus = new HashSet<string>(manifest.FocusItemIds, StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.Items)
        {
            string mark = focus.Contains(item.Id) ? "*" : " ";
            string from = item.From.Count > 0 ? $" ← {string.Join(",", item.From)}" : string.Empty;
            string blurb = string.IsNullOrWhiteSpace(item.Blurb) ? "" : $" — {item.Blurb}";
            sb.AppendLine(
                $"- [{mark}] `{item.Id}` {item.Title} ({item.Kind}, {item.Chars}c){from}{blurb}");
        }

        if (manifest.RecentProvenance.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Recent provenance");
            sb.AppendLine();
            foreach (var evt in manifest.RecentProvenance.TakeLast(8))
            {
                sb.AppendLine(
                    $"- {evt.Utc:MM-dd HH:mm} {evt.Op} {evt.Kind} {evt.Title ?? evt.ItemId}" +
                    (evt.DerivedFrom is { Count: > 0 } ? $" from {string.Join(",", evt.DerivedFrom)}" : string.Empty));
            }
        }

        string text = sb.ToString().TrimEnd();
        if (maxCharacters <= 0 || text.Length <= maxCharacters)
        {
            return text;
        }

        if (maxCharacters <= 40)
        {
            return text[..maxCharacters];
        }

        return text[..(maxCharacters - 15)].TrimEnd() + "\n…(truncated)";
    }

    private static string BuildDefaultSummary(LibraryProject project, List<ProjectAgentItem> items)
    {
        int sources = items.Count(i => i.Kind == LibraryItemKind.Source);
        int research = items.Count(i => i.Kind == LibraryItemKind.Research);
        int red = items.Count(i => i.Kind == LibraryItemKind.RedTeam);
        int summarize = items.Count(i => i.Kind == LibraryItemKind.Summarize);
        int discuss = items.Count(i => i.Kind == LibraryItemKind.Discuss);
        int blog = items.Count(i => i.Kind == LibraryItemKind.Blog);
        int notes = items.Count(i => i.Kind == LibraryItemKind.Note);
        string latest = items.FirstOrDefault()?.Title ?? "(empty)";
        string text =
            $"Items: {items.Count} (src {sources}, research {research}, red-team {red}, summarize {summarize}, discuss {discuss}, blog {blog}, notes {notes}). " +
            $"Latest: {latest}." +
            (string.IsNullOrWhiteSpace(project.Description) ? string.Empty : $" {project.Description.Trim()}");
        return Truncate(text, MaxSummaryChars);
    }

    private static List<string> SuggestFocusItemIds(List<ProjectAgentItem> items)
    {
        var focus = new List<string>();
        var latestResearch = items.FirstOrDefault(i => i.Kind == LibraryItemKind.Research);
        var latestRed = items.FirstOrDefault(i => i.Kind == LibraryItemKind.RedTeam);
        var latestSource = items.FirstOrDefault(i => i.Kind == LibraryItemKind.Source);

        if (latestResearch is not null)
        {
            focus.Add(latestResearch.Id);
        }

        if (latestRed is not null)
        {
            focus.Add(latestRed.Id);
        }

        if (latestSource is not null && focus.Count < 2)
        {
            focus.Add(latestSource.Id);
        }

        if (focus.Count == 0)
        {
            var latestNote = items.FirstOrDefault(i => i.Kind == LibraryItemKind.Note);
            if (latestNote is not null)
            {
                focus.Add(latestNote.Id);
            }
        }

        return focus.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
    }

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max)
        {
            return text;
        }

        return text[..(max - 1)].TrimEnd() + "…";
    }
}
