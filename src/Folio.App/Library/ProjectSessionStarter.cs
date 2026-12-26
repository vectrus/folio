using System.Text;

namespace Folio.App.Library;

public sealed record ProjectSessionSeed(
    string DocumentTitle,
    string DocumentMarkdown,
    string ProjectId,
    IReadOnlyList<string> FocusItemIds,
    IReadOnlyList<string> DerivedFromItemIds,
    string Mode);

/// <summary>
/// Builds a token-efficient seed document for Continue Research / Red-team from a project.
/// Prefers focus / latest notes over dumping every file.
/// </summary>
public static class ProjectSessionStarter
{
    public const int DefaultMaxDocumentChars = 120_000;

    public static ProjectSessionSeed Build(
        LibraryStore store,
        string projectId,
        string mode,
        int maxDocumentCharacters = DefaultMaxDocumentChars)
    {
        var project = store.GetProject(projectId)
            ?? throw new InvalidOperationException("Project not found.");

        var manifest = store.GetAgentManifest(projectId);
        var focusIds = ResolveFocusIds(project, manifest);

        string title;
        string markdown;
        var derived = new List<string>();

        if (string.Equals(mode, "red-team", StringComparison.OrdinalIgnoreCase))
        {
            (title, markdown, derived) = BuildRedTeamDocument(store, project, focusIds, maxDocumentCharacters);
        }
        else
        {
            (title, markdown, derived) = BuildResearchDocument(store, project, focusIds, maxDocumentCharacters);
        }

        if (string.IsNullOrWhiteSpace(markdown))
        {
            markdown =
                $"# {project.Name}\n\n" +
                (string.IsNullOrWhiteSpace(project.Goal) ? string.Empty : $"Goal: {project.Goal}\n\n") +
                (string.IsNullOrWhiteSpace(project.Summary) ? "Empty project — add sources first." : project.Summary);
            title = project.Name;
        }

        return new ProjectSessionSeed(
            DocumentTitle: title,
            DocumentMarkdown: markdown,
            ProjectId: project.Id,
            FocusItemIds: focusIds,
            DerivedFromItemIds: derived,
            Mode: mode);
    }

    private static List<string> ResolveFocusIds(LibraryProject project, ProjectAgentManifest? manifest)
    {
        var ids = new List<string>();
        if (project.FocusItemIds is { Count: > 0 })
        {
            ids.AddRange(project.FocusItemIds);
        }
        else if (manifest?.FocusItemIds is { Count: > 0 })
        {
            ids.AddRange(manifest.FocusItemIds);
        }

        return ids
            .Where(id => project.Items.Any(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static (string Title, string Markdown, List<string> Derived) BuildResearchDocument(
        LibraryStore store,
        LibraryProject project,
        IReadOnlyList<string> focusIds,
        int maxChars)
    {
        var derived = new List<string>();
        LibraryItem? latestResearch = PickLatest(project, focusIds, LibraryItemKind.Research)
            ?? PickLatest(project, focusIds: null, LibraryItemKind.Research);

        if (latestResearch is not null)
        {
            derived.Add(latestResearch.Id);
            string body = SafeRead(store, project.Id, latestResearch.Id);
            string md = Truncate(
                $"# Continue research: {project.Name}\n\n" +
                (string.IsNullOrWhiteSpace(project.Goal) ? string.Empty : $"Goal: {project.Goal}\n\n") +
                $"## Prior research notes: {latestResearch.Title}\n\n{body}",
                maxChars);
            return ($"{project.Name} (continue research)", md, derived);
        }

        return BuildFromSources(store, project, focusIds, maxChars, heading: "Research sources");
    }

    private static (string Title, string Markdown, List<string> Derived) BuildRedTeamDocument(
        LibraryStore store,
        LibraryProject project,
        IReadOnlyList<string> focusIds,
        int maxChars)
    {
        LibraryItem? source = PickLatest(project, focusIds, LibraryItemKind.Source)
            ?? PickLatest(project, focusIds: null, LibraryItemKind.Source);
        LibraryItem? research = PickLatest(project, focusIds, LibraryItemKind.Research)
            ?? PickLatest(project, focusIds: null, LibraryItemKind.Research);

        if (source is not null)
        {
            var derived = new List<string> { source.Id };
            string body = SafeRead(store, project.Id, source.Id);
            var sb = new StringBuilder();
            sb.AppendLine($"# Red-team: {project.Name}");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(project.Goal))
            {
                sb.AppendLine($"Goal: {project.Goal}");
                sb.AppendLine();
            }

            sb.AppendLine($"## Source: {source.Title}");
            sb.AppendLine();
            sb.AppendLine(body.Trim());

            if (research is not null && !string.Equals(research.Id, source.Id, StringComparison.OrdinalIgnoreCase))
            {
                int remaining = maxChars - sb.Length - 80;
                if (remaining > 400)
                {
                    derived.Add(research.Id);
                    string notes = SafeRead(store, project.Id, research.Id);
                    sb.AppendLine();
                    sb.AppendLine("---");
                    sb.AppendLine();
                    sb.AppendLine($"## Prior research (excerpt): {research.Title}");
                    sb.AppendLine();
                    sb.Append(Truncate(notes, remaining));
                }
            }

            return ($"{project.Name} (red-team)", Truncate(sb.ToString(), maxChars), derived);
        }

        if (research is not null)
        {
            var derived = new List<string> { research.Id };
            string body = SafeRead(store, project.Id, research.Id);
            return (
                $"{project.Name} (red-team)",
                Truncate($"# Red-team: {project.Name}\n\n## Research notes: {research.Title}\n\n{body}", maxChars),
                derived);
        }

        return BuildFromSources(store, project, focusIds, maxChars, heading: "Red-team sources");
    }

    private static (string Title, string Markdown, List<string> Derived) BuildFromSources(
        LibraryStore store,
        LibraryProject project,
        IReadOnlyList<string> focusIds,
        int maxChars,
        string heading)
    {
        var derived = new List<string>();
        var sb = new StringBuilder();
        sb.AppendLine($"# {project.Name}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(project.Goal))
        {
            sb.AppendLine($"Goal: {project.Goal}");
            sb.AppendLine();
        }

        sb.AppendLine($"## {heading}");
        sb.AppendLine();

        IEnumerable<LibraryItem> candidates = project.Items
            .Where(i => !i.IsCompanionCopy &&
                        i.Kind is LibraryItemKind.Source or LibraryItemKind.Other or LibraryItemKind.Summarize)
            .OrderByDescending(i => i.CreatedUtc);

        if (focusIds.Count > 0)
        {
            var wanted = new HashSet<string>(focusIds, StringComparer.OrdinalIgnoreCase);
            var focused = project.Items.Where(i => wanted.Contains(i.Id)).ToList();
            if (focused.Count > 0)
            {
                candidates = focused.OrderByDescending(i => i.CreatedUtc);
            }
        }

        foreach (var item in candidates)
        {
            string body = SafeRead(store, project.Id, item.Id);
            var section = new StringBuilder();
            section.AppendLine($"### {item.Title} ({item.Kind})");
            if (!string.IsNullOrWhiteSpace(item.SourceHint))
            {
                section.AppendLine($"Source: {item.SourceHint}");
            }

            section.AppendLine();
            section.AppendLine(body.Trim());
            section.AppendLine();

            if (sb.Length + section.Length > maxChars)
            {
                int remaining = maxChars - sb.Length;
                if (remaining > 120)
                {
                    sb.Append(section.ToString().AsSpan(0, remaining));
                    sb.AppendLine();
                    sb.AppendLine("…(truncated)");
                    derived.Add(item.Id);
                }

                break;
            }

            sb.Append(section);
            derived.Add(item.Id);
        }

        return ($"{project.Name}", sb.ToString().TrimEnd(), derived);
    }

    private static LibraryItem? PickLatest(
        LibraryProject project,
        IReadOnlyList<string>? focusIds,
        LibraryItemKind kind)
    {
        IEnumerable<LibraryItem> items = project.Items.Where(i => !i.IsCompanionCopy && i.Kind == kind);
        if (focusIds is { Count: > 0 })
        {
            var wanted = new HashSet<string>(focusIds, StringComparer.OrdinalIgnoreCase);
            var focused = items.Where(i => wanted.Contains(i.Id)).ToList();
            if (focused.Count > 0)
            {
                items = focused;
            }
        }

        return items.OrderByDescending(i => i.CreatedUtc).FirstOrDefault();
    }

    private static string SafeRead(LibraryStore store, string projectId, string itemId)
    {
        try
        {
            return store.ReadItemMarkdown(projectId, itemId);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Truncate(string text, int maxChars)
    {
        if (maxChars <= 0 || text.Length <= maxChars)
        {
            return text;
        }

        if (maxChars <= 20)
        {
            return text[..maxChars];
        }

        return text[..(maxChars - 15)].TrimEnd() + "\n…(truncated)";
    }
}
