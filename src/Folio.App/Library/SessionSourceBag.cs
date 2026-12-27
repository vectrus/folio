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

    public string FormatSourcesMarkdown(int maxCharacters)
    {
        if (_sources.Count == 0 || maxCharacters <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("These files, books, URLs, memory items, and pasted notes were attached to this session.");
        sb.AppendLine("Use their contents. Do not say a referenced book is missing when its text is here.");
        sb.AppendLine();

        // A local check is short and saves recalculation, so a long book must not push it out.
        foreach (var source in _sources.OrderBy(s => s.Kind == SessionSourceKind.LocalCheck ? 0 : 1))
        {
            var section = new StringBuilder();
            string kind = source.Kind == SessionSourceKind.LocalCheck ? "local check" : source.Kind.ToString();
            section.AppendLine($"### {source.Title} ({kind})");
            if (!string.IsNullOrWhiteSpace(source.Url))
            {
                section.AppendLine($"URL: {source.Url}");
            }

            if (!string.IsNullOrWhiteSpace(source.Hint))
            {
                section.AppendLine($"Source: {source.Hint}");
            }

            section.AppendLine();
            section.AppendLine(string.IsNullOrWhiteSpace(source.Markdown) ? "(no extracted text)" : source.Markdown.Trim());
            section.AppendLine();

            string chunk = source.LocalOnly ? LocalOnlyText.Label(section.ToString()) : section.ToString();
            if (sb.Length + chunk.Length > maxCharacters)
            {
                int remaining = maxCharacters - sb.Length;
                if (remaining > 80)
                {
                    sb.Append(chunk.AsSpan(0, remaining));
                    sb.AppendLine();
                    sb.AppendLine("…(truncated)");
                }

                break;
            }

            sb.Append(chunk);
        }

        return sb.ToString().TrimEnd();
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
