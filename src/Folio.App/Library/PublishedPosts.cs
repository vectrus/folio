using System.Text.RegularExpressions;

namespace Folio.App.Library;

/// <summary>
/// The author's own published posts, as material for the models. They count as the author's words, with or
/// without sources in them. They prove what the author wrote, and nothing else.
/// </summary>
public static class PublishedPosts
{
    /// <summary>Said once wherever published posts are in a prompt.</summary>
    public const string PromptNote =
        "An item marked as a published post is the author's own earlier work, in the author's own words. Use it for what the author " +
        "thinks and wrote before, also when it names no sources, and link its address when you refer to it. It is not independent " +
        "proof of a fact.";

    /// <summary>For the line under a title in a prompt.</summary>
    public static string Line(ArticlePublication publication) =>
        $"Published post by the author, {GeometricMemoryTime.Day(publication.Date)}" +
        (publication.Url is null ? $", {publication.Place}" : ": " + publication.Url);

    /// <summary>True for two language versions of one post.</summary>
    public static bool AreTranslations(ArticlePublication? a, ArticlePublication? b) =>
        a is not null && b is not null &&
        (a.TranslationOf is not null || b.TranslationOf is not null) &&
        SameAddress(a.TranslationOf ?? a.Url, b.TranslationOf ?? b.Url);

    /// <summary>A closing slash, a place in the page, and http instead of https do not make another address.</summary>
    public static bool SameAddress(string? a, string? b)
    {
        static string Plain(string url) => Regex.Replace(url.Trim().Split('#')[0].Replace("/?", "?").TrimEnd('/'), @"^https?://(www\.)?", string.Empty, RegexOptions.IgnoreCase);
        return a is not null && b is not null && string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);
    }

    public static ArticlePublication? AtAddress(LibraryStore store, string? url) =>
        store.ListProjects().SelectMany(p => p.Items).Select(i => i.Publication)
            .FirstOrDefault(p => p is not null && SameAddress(p.Url, url));

    /// <summary>
    /// The posts about a subject, the best one first. They do not compete with books and notes for a place.
    /// With <paramref name="language"/>, only posts in that language, and the newest ones fill up what is left.
    /// </summary>
    public static IReadOnlyList<SessionSource> Find(
        LibraryStore store, string subject, int count, IEnumerable<string> skipItemIds, string? language = null)
    {
        var skip = new HashSet<string>(skipItemIds, StringComparer.OrdinalIgnoreCase);
        var others = new List<string>();
        var posts = new Dictionary<string, (string ProjectId, LibraryItem Item)>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> closed = store.ListPrivateProjectIds();
        foreach (LibraryProject project in store.ListProjects())
        {
            foreach (LibraryItem item in project.Items)
            {
                bool use = item.Publication is { } publication && !item.IsLink && !item.IsCompanionCopy && !item.HiddenFromMemory &&
                           !skip.Contains(item.Id) && !closed.Contains(project.Id) &&
                           (language is null || string.IsNullOrEmpty(publication.Language) ||
                            language.StartsWith(publication.Language, StringComparison.OrdinalIgnoreCase));
                if (use)
                {
                    posts[item.Id] = (project.Id, item);
                }
                else
                {
                    others.Add(GeometricMemoryMath.NodeId(project.Id, item.Id));
                }
            }
        }

        if (posts.Count == 0)
        {
            return [];
        }

        IEnumerable<string> found = GeometricMemoryStore.ForLibrary(store)
            .Query(store, subject, 20_000, topK: count, excludeNodeIds: others)
            .Hits.Select(h => h.Node.ItemId);
        if (language is not null)
        {
            found = found.Concat(posts.Values.OrderByDescending(p => p.Item.Publication!.Date).Select(p => p.Item.Id)).Distinct();
        }

        var sources = new List<SessionSource>();
        foreach (string id in found.Where(posts.ContainsKey).Take(count))
        {
            var (projectId, item) = posts[id];
            try
            {
                sources.Add(LibraryMentionFinder.ToSource(projectId, item, store.ReadItemMarkdown(projectId, id)));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The file is gone or locked. The other posts are still useful.
            }
        }

        return sources;
    }
}
