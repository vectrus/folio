using System.Text;

namespace Folio.App.Library;

public sealed record LibraryContextResult(string Markdown, int ItemCount, bool Truncated, string Summary);

/// <summary>
/// Builds optional local-library context for Research / Red-team prompts.
/// Prefers the compact agent.json brief, then only expands focus / selected files.
/// </summary>
public static class LibraryContextBuilder
{
    public static LibraryContextResult Build(
        LibraryStore store,
        string projectId,
        IReadOnlyCollection<string>? itemIds,
        int maxCharacters)
    {
        var built = BuildCore(store, projectId, itemIds, maxCharacters);
        return built.Markdown.Length > 0 && store.GetProject(projectId)?.Sharing == ProjectSharing.LocalModelsOnly
            ? built with { Markdown = LocalOnlyText.Label(built.Markdown) }
            : built;
    }

    /// <summary>The items that a session reads when a project is attached without choosing any.</summary>
    public static IReadOnlyList<LibraryItem> DefaultItems(LibraryStore store, string projectId) =>
        store.GetProject(projectId) is { } project
            ? DefaultItems(project, store.GetAgentManifest(projectId) ?? ProjectAgentSync.BuildManifest(project))
            : [];

    private static IReadOnlyList<LibraryItem> DefaultItems(LibraryProject project, ProjectAgentManifest manifest)
    {
        var focus = new HashSet<string>(manifest.FocusItemIds, StringComparer.OrdinalIgnoreCase);
        var focused = project.Items.Where(i => focus.Contains(i.Id)).ToList();
        return focused.Count > 0 ? focused : project.Items;
    }

    private static LibraryContextResult BuildCore(
        LibraryStore store,
        string projectId,
        IReadOnlyCollection<string>? itemIds,
        int maxCharacters)
    {
        if (maxCharacters <= 0)
        {
            return new LibraryContextResult(string.Empty, 0, Truncated: true, "No budget left for library context.");
        }

        var project = store.GetProject(projectId);
        if (project is null)
        {
            return new LibraryContextResult(string.Empty, 0, Truncated: false, "Project not found.");
        }

        var manifest = store.GetAgentManifest(projectId) ?? ProjectAgentSync.BuildManifest(project);
        string brief = ProjectAgentSync.FormatBriefMarkdown(manifest, Math.Min(maxCharacters, 4_000));

        var sb = new StringBuilder();
        sb.AppendLine(brief);
        sb.AppendLine();

        IEnumerable<LibraryItem> items = project.Items;
        if (itemIds is { Count: > 0 })
        {
            var wanted = new HashSet<string>(itemIds, StringComparer.OrdinalIgnoreCase);
            items = project.Items.Where(i => wanted.Contains(i.Id));
        }
        else
        {
            items = DefaultItems(project, manifest);
        }

        var selected = items.OrderBy(i => i.CreatedUtc).ToList();
        if (selected.Count == 0 && project.Items.Count == 0)
        {
            string onlyBrief = sb.ToString().TrimEnd();
            if (onlyBrief.Length > maxCharacters)
            {
                onlyBrief = onlyBrief[..Math.Max(0, maxCharacters - 15)].TrimEnd() + "\n…(truncated)";
                return new LibraryContextResult(onlyBrief, 0, Truncated: true, "Agent brief only (truncated).");
            }

            return new LibraryContextResult(onlyBrief, 0, Truncated: false, "Agent brief only (empty project).");
        }

        sb.AppendLine("## Selected file bodies");
        if (selected.Any(i => i.Publication is not null))
        {
            sb.AppendLine(PublishedPosts.PromptNote);
        }

        sb.AppendLine();

        int included = 0;
        bool truncated = false;
        var sources = selected.Any(i => i.IsLink || i.DerivedFromItemIds is { Count: > 0 })
            ? new DerivedSources(store, store.ListProjects())
            : null;

        foreach (var item in selected)
        {
            string body;
            try
            {
                body = store.ReadItemMarkdown(projectId, item.Id);
            }
            catch
            {
                truncated = true;
                continue;
            }

            var section = new StringBuilder();
            section.AppendLine($"### {item.Title} ({item.Kind}) `{item.Id}`");
            if (item.Publication is { } publication)
            {
                section.AppendLine(PublishedPosts.Line(publication));
            }
            else if (!string.IsNullOrWhiteSpace(item.SourceHint))
            {
                section.AppendLine($"Source: {item.SourceHint}");
            }

            if (item.DerivedFromItemIds is { Count: > 0 })
            {
                section.AppendLine($"Derived from: {string.Join(", ", item.DerivedFromItemIds)}");
            }

            if (sources?.StatusOf(item.Id)?.PromptNote is { } sourceNote)
            {
                section.AppendLine(sourceNote);
            }

            section.AppendLine();
            section.AppendLine(body.Trim());
            section.AppendLine();

            string chunk = section.ToString();
            if (sb.Length + chunk.Length > maxCharacters)
            {
                int remaining = maxCharacters - sb.Length;
                if (remaining > 80)
                {
                    sb.Append(chunk.AsSpan(0, remaining));
                    sb.AppendLine();
                    sb.AppendLine("…(truncated)");
                    included++;
                }

                truncated = true;
                break;
            }

            sb.Append(chunk);
            included++;
        }

        if (included == 0 && selected.Count > 0)
        {
            string briefOnly = brief;
            if (briefOnly.Length > maxCharacters)
            {
                briefOnly = briefOnly[..Math.Max(0, maxCharacters - 15)].TrimEnd() + "\n…(truncated)";
                truncated = true;
            }

            return new LibraryContextResult(
                briefOnly,
                0,
                Truncated: true,
                "Agent brief only — selected bodies did not fit.");
        }

        string summary = truncated
            ? $"Agent brief + {included}/{selected.Count} file(s) (truncated)."
            : $"Agent brief + {included} file(s).";

        return new LibraryContextResult(sb.ToString().TrimEnd(), included, truncated, summary);
    }
}
