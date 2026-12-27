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
        IReadOnlyCollection<string> alreadyIncludedItemIds,
        string? currentProjectId = null)
    {
        var included = new HashSet<string>(alreadyIncludedItemIds, StringComparer.OrdinalIgnoreCase);
        var includedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<SessionSource>();
        var urls = new HashSet<string>(ResearchProvenance.ExtractUrls(corpus), StringComparer.OrdinalIgnoreCase);

        foreach (var project in store.ListProjects())
        {
            if (project.Sharing != ProjectSharing.Shared &&
                !string.Equals(project.Id, currentProjectId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var item in project.Items)
            {
                if (item.HiddenFromMemory ||
                    included.Contains(item.Id) ||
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

                found.Add(ToSource(project.Id, item, markdown, project.Sharing == ProjectSharing.LocalModelsOnly));
                included.Add(item.Id);
            }
        }

        // Language versions of one post say the same. The version whose address is named goes first, then the original.
        return found
            .Where(s => !found.Any(o => o != s && PublishedPosts.AreTranslations(s.Publication, o.Publication) && Rank(o) < Rank(s)))
            .ToList();

        int Rank(SessionSource post) =>
            urls.Any(u => PublishedPosts.SameAddress(u, post.Url)) ? 0
            : corpus.Contains(post.Title, StringComparison.OrdinalIgnoreCase) ? 1
            : post.Publication!.TranslationOf is null ? 2 : 3 + found.IndexOf(post);
    }

    /// <summary>
    /// Library documents that an article, its research, or a question names. Notes of an earlier blog session
    /// stay out: they are drafts, not material.
    /// </summary>
    public static IReadOnlyList<SessionSource> FindForArticle(
        LibraryStore store,
        string corpus,
        IReadOnlyCollection<string> skipItemIds,
        string documentTitle,
        string documentMarkdown,
        string? currentProjectId = null) =>
        string.IsNullOrWhiteSpace(corpus)
            ? []
            : FindRelatedSources(store, corpus, skipItemIds, currentProjectId)
                .Where(s => !string.IsNullOrWhiteSpace(s.Markdown) &&
                            (s.Publication is not null || !s.Markdown.TrimStart().StartsWith("# Blog draft:", StringComparison.Ordinal)) &&
                            !string.Equals(s.Title, documentTitle, StringComparison.OrdinalIgnoreCase) &&
                            !LibraryContentIdentity.SameContent(s.Markdown, documentMarkdown))
                .Take(MaxForArticle)
                .ToList();

    /// <summary>More documents would leave each of them too little room.</summary>
    public const int MaxForArticle = 6;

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

    /// <summary>The first item with this title. When several share it, one that also has this text goes first.</summary>
    public static (LibraryProject Project, LibraryItem Item)? FindProjectItemByTitle(
        LibraryStore store,
        string title,
        string? markdown = null)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        (LibraryProject Project, LibraryItem Item)? first = null;
        foreach (var project in store.ListProjects())
        {
            foreach (var item in project.Items.Where(i =>
                         string.Equals(i.Title, title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                         string.IsNullOrWhiteSpace(i.Audience)))
            {
                if (markdown is null || HasText(store, project.Id, item.Id, markdown))
                {
                    return (project, item);
                }

                first ??= (project, item);
            }
        }

        return first;
    }

    private static bool HasText(LibraryStore store, string projectId, string itemId, string markdown)
    {
        try
        {
            return LibraryContentIdentity.SameContent(store.ReadItemMarkdown(projectId, itemId), markdown);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsMentioned(
        LibraryItem item,
        string markdown,
        string corpus,
        HashSet<string> urls)
    {
        if (item.Publication?.Url is { } address)
        {
            // The address of a translation starts with that of the original, so the whole address counts.
            if (urls.Any(u => PublishedPosts.SameAddress(u, address)))
            {
                return true;
            }
        }
        else if (!string.IsNullOrWhiteSpace(item.SourceHint) &&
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

    public static SessionSource ToSource(
        string projectId,
        LibraryItem item,
        string markdown,
        bool localOnly = false) =>
        new(
            item.Title,
            LocalCheckSource.IsLocalCheckHint(item.SourceHint) ? SessionSourceKind.LocalCheck : SessionSourceKind.Library,
            markdown,
            url: item.Publication?.Url ?? (item.SourceHint is not null && item.SourceHint.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? item.SourceHint
                : null),
            hint: item.SourceHint,
            libraryProjectId: projectId,
            libraryItemId: item.Id,
            localOnly: localOnly,
            publication: item.Publication);
}
