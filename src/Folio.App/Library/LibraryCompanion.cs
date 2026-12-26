using System.Text;
using Folio.App.Ai;

namespace Folio.App.Library;

/// <summary>
/// Helpers for reading research notes. Library projects keep the original files.
/// </summary>
public static class LibraryCompanion
{
    public static bool LooksLikeAiNotes(string? title, string? markdown)
    {
        string text = markdown ?? string.Empty;
        string name = title ?? string.Empty;
        return text.Contains("## A (", StringComparison.Ordinal) ||
               text.Contains("- Model A:", StringComparison.Ordinal) ||
               text.StartsWith("# Research notes", StringComparison.OrdinalIgnoreCase) ||
               text.StartsWith("# Blog draft", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("research", StringComparison.OrdinalIgnoreCase);
    }

    public static string BuildHumanMarkdown(string title, string markdown)
    {
        string body = markdown ?? string.Empty;
        if (LooksLikeAiNotes(title, body))
        {
            string extracted = ExtractReadableNotes(body);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                body = extracted;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("# " + (string.IsNullOrWhiteSpace(title) ? "Notes" : title.Trim()));
        sb.AppendLine();
        sb.AppendLine("Human reading copy. This version is for reading, not for agent bookkeeping.");
        sb.AppendLine();
        sb.AppendLine(StripAgentFrontMatter(body).Trim());
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static string BuildAiMarkdown(string title, string markdown, string? sourceHint, LibraryItemKind kind)
    {
        string body = (markdown ?? string.Empty).Trim();
        var sb = new StringBuilder();
        sb.AppendLine("# AI research pack: " + (string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim()));
        sb.AppendLine();
        sb.AppendLine("Use this pack for further research. Prefer labelled facts, links, and the source text. Do not invent missing passages.");
        sb.AppendLine();
        sb.AppendLine("- Kind: " + kind);
        if (!string.IsNullOrWhiteSpace(sourceHint))
        {
            sb.AppendLine("- Source: " + sourceHint.Trim());
        }

        var urls = ResearchProvenance.ExtractUrls(body);
        if (urls.Count > 0)
        {
            sb.AppendLine("- Links: " + urls.Count);
        }

        sb.AppendLine();
        sb.AppendLine("## Outline");
        sb.AppendLine();
        bool anyHeading = false;
        foreach (string raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('#'))
            {
                sb.AppendLine(line);
                anyHeading = true;
            }
        }

        if (!anyHeading)
        {
            sb.AppendLine("- (no headings)");
        }

        if (urls.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Links");
            sb.AppendLine();
            foreach (string url in urls)
            {
                sb.AppendLine("- " + url);
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Source text");
        sb.AppendLine();
        sb.AppendLine(body);
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static void EnsureProjectCompanions(LibraryStore store, string projectId)
    {
        ArgumentNullException.ThrowIfNull(store);
        _ = projectId;
        store.RemoveCompanionCopies();
    }

    private static string ExtractReadableNotes(string markdown)
    {
        string text = markdown.Replace("\r\n", "\n");
        int summary = text.IndexOf("## 1) Subject summary", StringComparison.OrdinalIgnoreCase);
        if (summary >= 0)
        {
            int nextSpeaker = text.IndexOf("\n## B (", summary, StringComparison.Ordinal);
            string slice = nextSpeaker > summary ? text[summary..nextSpeaker] : text[summary..];
            return slice.Trim();
        }

        int firstHeading = text.IndexOf("\n# ", StringComparison.Ordinal);
        if (firstHeading >= 0)
        {
            return text[firstHeading..].Trim();
        }

        return StripAgentFrontMatter(text);
    }

    private static string StripAgentFrontMatter(string markdown)
    {
        var lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        int start = 0;
        while (start < lines.Length)
        {
            string line = lines[start].Trim();
            if (line.Length == 0 ||
                line.StartsWith("- Model ", StringComparison.Ordinal) ||
                line.StartsWith("- Generated:", StringComparison.Ordinal) ||
                line.StartsWith("- Folio skill:", StringComparison.Ordinal) ||
                line.StartsWith("- Global ", StringComparison.Ordinal) ||
                line.StartsWith("- Geometric memory:", StringComparison.Ordinal) ||
                line.StartsWith("- Web search", StringComparison.Ordinal) ||
                line.StartsWith("- Session sources:", StringComparison.Ordinal) ||
                line.StartsWith("- Further reading:", StringComparison.Ordinal) ||
                line.StartsWith("- Mode:", StringComparison.Ordinal) ||
                line.StartsWith("- Language:", StringComparison.Ordinal) ||
                line.StartsWith("- Status:", StringComparison.Ordinal) ||
                line.StartsWith("- Author examples:", StringComparison.Ordinal) ||
                line.StartsWith("# Research notes", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("# Blog draft", StringComparison.OrdinalIgnoreCase))
            {
                start++;
                continue;
            }

            break;
        }

        return string.Join("\n", lines.Skip(start)).Trim();
    }
}
