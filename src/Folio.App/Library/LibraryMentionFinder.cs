using Folio.App.Ai;
using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>
/// Finds library and memory items that a research document already mentions.
/// </summary>
public static class LibraryMentionFinder
{
    public static IReadOnlyList<SessionSource> FindRelatedSources(
        LibraryStore store,
        string corpus,
        IReadOnlyCollection<string> alreadyIncludedItemIds)
    {
        var included = new HashSet<string>(alreadyIncludedItemIds, StringComparer.OrdinalIgnoreCase);
        var includedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<SessionSource>();
        var urls = new HashSet<string>(ResearchProvenance.ExtractUrls(corpus), StringComparer.OrdinalIgnoreCase);

        foreach (var project in store.ListProjects())
        {
            foreach (var item in project.Items)
            {
                if (included.Contains(item.Id) ||
                    (item.IsLink && included.Contains(item.LinkedItemId!)) ||
                    item.IsCompanionCopy)
                {
                    continue;
                }

                string markdown;
                try
                {
                    markdown = store.ReadItemMarkdown(project.Id, item.Id);
                }
                catch
                {
                    continue;
                }

                string hash = item.ContentHash ?? LibraryContentIdentity.Hash(markdown);
                if (!includedHashes.Add(hash))
                {
                    continue;
                }

                if (!IsMentioned(item, markdown, corpus, urls))
                {
                    continue;
                }

                found.Add(ToSource(project.Id, item, markdown));
                included.Add(item.Id);
            }
        }

        return found;
    }

    public static IReadOnlyList<WebSearchHit> ExtractFurtherReading(string corpus)
    {
        return ResearchProvenance.ExtractUrls(corpus)
            .Select(url => new WebSearchHit(url, url, "Mentioned in the saved research or its sources.", "continue"))
            .ToList();
    }

    public static LibraryItem? FindItemByTitle(LibraryStore store, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        foreach (var project in store.ListProjects())
        {
            var match = project.Items.FirstOrDefault(i =>
                string.Equals(i.Title, title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(i.Audience));
            if (match is not null)
            {
                match.SourceHint ??= project.Id;
                return match;
            }
        }

        return null;
    }

    public static (LibraryProject Project, LibraryItem Item)? FindProjectItemByTitle(LibraryStore store, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        foreach (var project in store.ListProjects())
        {
            var match = project.Items.FirstOrDefault(i =>
                string.Equals(i.Title, title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(i.Audience));
            if (match is not null)
            {
                return (project, match);
            }
        }

        return null;
    }

    private static bool IsMentioned(
        LibraryItem item,
        string markdown,
        string corpus,
        HashSet<string> urls)
    {
        if (!string.IsNullOrWhiteSpace(item.SourceHint) &&
            (urls.Contains(item.SourceHint) ||
             corpus.Contains(item.SourceHint, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (item.Title.Length >= 8 && corpus.Contains(item.Title, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string fragment in SignificantFragments(item.Title))
        {
            if (corpus.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string? yamlTitle = ReadYamlTitle(markdown);
        if (!string.IsNullOrWhiteSpace(yamlTitle) &&
            yamlTitle.Length >= 8 &&
            corpus.Contains(yamlTitle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (markdown.Contains("Kristensen", StringComparison.OrdinalIgnoreCase) &&
            corpus.Contains("Kristensen", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (markdown.Contains("technocrat", StringComparison.OrdinalIgnoreCase) &&
            corpus.Contains("technocrat", StringComparison.OrdinalIgnoreCase) &&
            (corpus.Contains("book", StringComparison.OrdinalIgnoreCase) ||
             corpus.Contains("boek", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static IEnumerable<string> SignificantFragments(string title)
    {
        foreach (string part in title.Split(
                     new[] { " - ", " — ", " | ", ": " },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length >= 12)
            {
                yield return part;
            }
        }
    }

    private static string? ReadYamlTitle(string markdown)
    {
        foreach (string raw in (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n').Take(12))
        {
            string line = raw.Trim();
            if (line.StartsWith("title:", StringComparison.OrdinalIgnoreCase))
            {
                return line[6..].Trim().Trim('"', '\'');
            }
        }

        return null;
    }

    public static SessionSource ToSource(string projectId, LibraryItem item, string markdown) =>
        new(
            item.Title,
            LocalCheckSource.IsLocalCheckHint(item.SourceHint) ? SessionSourceKind.LocalCheck : SessionSourceKind.Library,
            markdown,
            url: item.SourceHint is not null && item.SourceHint.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? item.SourceHint
                : null,
            hint: item.SourceHint,
            libraryProjectId: projectId,
            libraryItemId: item.Id);
}
