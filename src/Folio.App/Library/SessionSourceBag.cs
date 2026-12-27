using System.Text;
using Folio.App.Search;

namespace Folio.App.Library;

/// <summary>
/// Extra sources and further-reading links for one Research or Blog window.
/// </summary>
public sealed class SessionSourceBag
{
    private readonly List<SessionSource> _sources = new();
    private readonly List<WebSearchHit> _furtherReading = new();

    public IReadOnlyList<SessionSource> Sources => _sources;
    public IReadOnlyList<WebSearchHit> FurtherReading => _furtherReading;

    public bool TryAdd(SessionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source.Markdown) && string.IsNullOrWhiteSpace(source.Url))
        {
            return false;
        }

        if (_sources.Any(existing =>
                string.Equals(existing.DedupeKey, source.DedupeKey, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(existing.Markdown) &&
                 !string.IsNullOrWhiteSpace(source.Markdown) &&
                 LibraryContentIdentity.SameContent(existing.Markdown, source.Markdown))))
        {
            return false;
        }

        _sources.Add(source);
        if (!string.IsNullOrWhiteSpace(source.Url))
        {
            TryAddFurtherReading(new WebSearchHit(source.Title, source.Url!, source.Hint ?? source.Title, "session"));
        }

        return true;
    }

    public bool Remove(string id)
    {
        int index = _sources.FindIndex(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        var removed = _sources[index];
        _sources.RemoveAt(index);
        DropFurtherReadingIfUnused(removed.Url);
        return true;
    }

    public bool RemoveFurtherReading(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        int index = _furtherReading.FindIndex(hit =>
            string.Equals(hit.Url, url.Trim(), StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        _furtherReading.RemoveAt(index);
        return true;
    }

    private void DropFurtherReadingIfUnused(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (_sources.Any(source =>
                string.Equals(source.Url, url, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        RemoveFurtherReading(url);
    }

    public void TryAddFurtherReading(WebSearchHit hit)
    {
        if (hit is null || string.IsNullOrWhiteSpace(hit.Url))
        {
            return;
        }

        if (_furtherReading.Any(existing =>
                string.Equals(existing.Url, hit.Url, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _furtherReading.Add(hit);
    }

    public void AddFurtherReading(IEnumerable<WebSearchHit>? hits)
    {
        if (hits is null)
        {
            return;
        }

        foreach (var hit in hits)
        {
            TryAddFurtherReading(hit);
        }
    }

    public string CombinedSearchText(string documentTitle, string documentMarkdown)
    {
        var sb = new StringBuilder();
        sb.AppendLine(documentTitle ?? string.Empty);
        sb.AppendLine(documentMarkdown ?? string.Empty);
        foreach (var source in _sources)
        {
            if (source.Kind == SessionSourceKind.LocalCheck)
            {
                // It repeats the document and names catalog sources, which would steer the search.
                continue;
            }

            sb.AppendLine(source.Title);
            sb.AppendLine(source.Markdown);
        }

        return sb.ToString();
    }

    public string FormatSourcesMarkdown(int maxCharacters) => FormatSources(maxCharacters, out _);

    /// <summary>How many sources do not fit in full. Every source keeps a share, so none is left out.</summary>
    public int CountShortened(int maxCharacters)
    {
        FormatSources(maxCharacters, out int shortened);
        return shortened;
    }

    private string FormatSources(int maxCharacters, out int shortened)
    {
        shortened = 0;
        if (_sources.Count == 0 || maxCharacters <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("These files, books, URLs, library and memory items, and pasted notes were attached to this session.");
        sb.AppendLine("Use their contents. Do not say a referenced book is missing when its text is here.");
        if (_sources.Any(s => s.Publication is not null))
        {
            sb.AppendLine(PublishedPosts.PromptNote);
        }

        sb.AppendLine();

        // A local check is short and saves recalculation, so a long book must not push it out.
        List<string> sections = _sources
            .OrderBy(s => s.Kind == SessionSourceKind.LocalCheck ? 0 : 1)
            .Select(Section)
            .ToList();
        int checks = _sources.Count(s => s.Kind == SessionSourceKind.LocalCheck);
        int[] room = Share(sections.Select(s => s.Length).ToList(), checks, Math.Max(0, maxCharacters - sb.Length));
        const string cut = "\n…(shortened)\n\n";
        for (int i = 0; i < sections.Count; i++)
        {
            if (room[i] >= sections[i].Length)
            {
                sb.Append(sections[i]);
                continue;
            }

            shortened++;
            if (room[i] > cut.Length + 60)
            {
                sb.Append(sections[i].AsSpan(0, room[i] - cut.Length)).Append(cut);
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string Section(SessionSource source)
    {
        var section = new StringBuilder();
        string kind = source.Kind == SessionSourceKind.LocalCheck ? "local check" : source.Kind.ToString();
        section.AppendLine($"### {source.Title} ({kind})");
        if (source.Publication is { } publication)
        {
            section.AppendLine(PublishedPosts.Line(publication));
        }
        else if (!string.IsNullOrWhiteSpace(source.Url))
        {
            section.AppendLine($"URL: {source.Url}");
        }

        if (!string.IsNullOrWhiteSpace(source.Hint) && source.Hint != source.Publication?.Url)
        {
            section.AppendLine($"Source: {source.Hint}");
        }

        section.AppendLine();
        section.AppendLine(string.IsNullOrWhiteSpace(source.Markdown) ? "(no extracted text)" : source.Markdown.Trim());
        section.AppendLine();
        return source.LocalOnly ? LocalOnlyText.Label(section.ToString()) : section.ToString();
    }

    /// <summary>The first sections go in whole; the others share the rest, and short ones leave room for long ones.</summary>
    internal static int[] Share(List<int> lengths, int first, int budget)
    {
        var room = new int[lengths.Count];
        for (int i = 0; i < first; i++)
        {
            room[i] = Math.Min(lengths[i], budget);
            budget -= room[i];
        }

        List<int> rest = Enumerable.Range(first, lengths.Count - first).OrderBy(i => lengths[i]).ToList();
        for (int k = 0; k < rest.Count; k++)
        {
            room[rest[k]] = Math.Min(lengths[rest[k]], budget / (rest.Count - k));
            budget -= room[rest[k]];
        }

        return room;
    }

    public string FormatFurtherReadingMarkdown()
    {
        if (_furtherReading.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Further reading from this session. Cite only these URLs, plus URLs already in the other provided sections.");
        sb.AppendLine();
        foreach (var hit in _furtherReading)
        {
            sb.Append("- [");
            sb.Append(string.IsNullOrWhiteSpace(hit.Title) ? hit.Url : hit.Title.Trim());
            sb.Append("](");
            sb.Append(hit.Url.Trim());
            sb.Append(')');
            if (!string.IsNullOrWhiteSpace(hit.Snippet))
            {
                sb.Append(" — ");
                sb.Append(hit.Snippet.Trim());
            }

            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }
}
