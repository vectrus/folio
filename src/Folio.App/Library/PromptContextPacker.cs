using System.Text;

namespace Folio.App.Library;

public sealed record PackedPromptContext(
    string LibraryMarkdown,
    string WebSearchMarkdown,
    bool LibraryTruncated,
    bool WebTruncated,
    string StatusSummary);

/// <summary>
/// Packs optional library + web-search digests under MaxInputCharacters.
/// Priority to keep: document &gt; library &gt; web (shrink web first, then library).
/// </summary>
public static class PromptContextPacker
{
    public static PackedPromptContext Pack(
        string documentMarkdown,
        string? libraryMarkdown,
        string? webSearchMarkdown,
        int maxInputCharacters)
    {
        int max = Math.Max(1, maxInputCharacters);
        int docLen = documentMarkdown?.Length ?? 0;
        if (docLen > max)
        {
            throw new InvalidOperationException(
                $"Document is too large ({docLen:N0} characters; limit is {max:N0}). " +
                "Raise Max input characters in Settings.");
        }

        int remaining = max - docLen;
        string library = libraryMarkdown?.Trim() ?? string.Empty;
        string web = webSearchMarkdown?.Trim() ?? string.Empty;
        bool webTruncated = false;
        bool libraryTruncated = false;

        int combined = library.Length + (library.Length > 0 && web.Length > 0 ? 2 : 0) + web.Length;
        if (combined > remaining)
        {
            // Shrink web first.
            int libraryReserve = Math.Min(library.Length, Math.Max(0, remaining / 2));
            int webBudget = Math.Max(0, remaining - libraryReserve);
            if (web.Length > webBudget)
            {
                web = Truncate(web, webBudget);
                webTruncated = true;
            }

            int libraryBudget = Math.Max(0, remaining - web.Length);
            if (library.Length > libraryBudget)
            {
                library = Truncate(library, libraryBudget);
                libraryTruncated = true;
            }
        }

        var status = new StringBuilder();
        if (library.Length > 0)
        {
            status.Append(libraryTruncated ? "Library context attached (truncated). " : "Library context attached. ");
        }

        if (web.Length > 0)
        {
            status.Append(webTruncated ? "Web search attached (truncated)." : "Web search attached.");
        }

        if (status.Length == 0)
        {
            status.Append("No optional context.");
        }

        return new PackedPromptContext(library, web, libraryTruncated, webTruncated, status.ToString().Trim());
    }

    public static string AppendOptionalSections(string basePrompt, string libraryMarkdown, string webMarkdown)
    {
        var sb = new StringBuilder(basePrompt.TrimEnd());
        if (!string.IsNullOrWhiteSpace(libraryMarkdown))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Local library context");
            sb.AppendLine();
            sb.AppendLine(libraryMarkdown.Trim());
        }

        if (!string.IsNullOrWhiteSpace(webMarkdown))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Web search results");
            sb.AppendLine();
            sb.AppendLine(webMarkdown.Trim());
        }

        return sb.ToString();
    }

    private static string Truncate(string text, int maxChars)
    {
        if (maxChars <= 0 || string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        if (text.Length <= maxChars)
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
