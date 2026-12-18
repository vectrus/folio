using System.Text;

namespace Folio.App.Library;

public sealed record PackedPromptContext(
    string LibraryMarkdown,
    string WebSearchMarkdown,
    bool LibraryTruncated,
    bool WebTruncated,
    string StatusSummary,
    string MemoryMarkdown = "",
    string GuidanceMarkdown = "",
    bool MemoryTruncated = false,
    bool GuidanceTruncated = false);

/// <summary>
/// Packs optional guidance + library + memory + web-search digests under MaxInputCharacters.
/// Priority to keep: document &gt; guidance &gt; library &gt; memory &gt; web.
/// </summary>
public static class PromptContextPacker
{
    public static PackedPromptContext Pack(
        string documentMarkdown,
        string? libraryMarkdown,
        string? webSearchMarkdown,
        int maxInputCharacters) =>
        Pack(documentMarkdown, libraryMarkdown, webSearchMarkdown, maxInputCharacters, null, null);

    public static PackedPromptContext Pack(
        string documentMarkdown,
        string? libraryMarkdown,
        string? webSearchMarkdown,
        int maxInputCharacters,
        string? memoryMarkdown,
        string? guidanceMarkdown)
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
        string guidance = guidanceMarkdown?.Trim() ?? string.Empty;
        string library = libraryMarkdown?.Trim() ?? string.Empty;
        string memory = memoryMarkdown?.Trim() ?? string.Empty;
        string web = webSearchMarkdown?.Trim() ?? string.Empty;
        bool webTruncated = false;
        bool memoryTruncated = false;
        bool libraryTruncated = false;
        bool guidanceTruncated = false;

        int combined = CombinedLength(guidance, library, memory, web);
        if (combined > remaining)
        {
            ShrinkToFit(ref web, remaining, guidance, library, memory, ref webTruncated);
            ShrinkToFit(ref memory, remaining, guidance, library, web, ref memoryTruncated);
            ShrinkToFit(ref library, remaining, guidance, memory, web, ref libraryTruncated);
            ShrinkToFit(ref guidance, remaining, library, memory, web, ref guidanceTruncated);
        }

        var status = new StringBuilder();
        if (guidance.Length > 0)
        {
            status.Append(guidanceTruncated ? "Global guidance attached (truncated). " : "Global guidance attached. ");
        }

        if (library.Length > 0)
        {
            status.Append(libraryTruncated ? "Library context attached (truncated). " : "Library context attached. ");
        }

        if (memory.Length > 0)
        {
            status.Append(memoryTruncated ? "Geometric memory attached (truncated). " : "Geometric memory attached. ");
        }

        if (web.Length > 0)
        {
            status.Append(webTruncated ? "Web search attached (truncated)." : "Web search attached.");
        }

        if (status.Length == 0)
        {
            status.Append("No optional context.");
        }

        return new PackedPromptContext(
            library,
            web,
            libraryTruncated,
            webTruncated,
            status.ToString().Trim(),
            memory,
            guidance,
            memoryTruncated,
            guidanceTruncated);
    }

    public static string AppendOptionalSections(string basePrompt, string libraryMarkdown, string webMarkdown) =>
        AppendOptionalSections(basePrompt, libraryMarkdown, webMarkdown, null, null);

    public static string AppendOptionalSections(
        string basePrompt,
        string libraryMarkdown,
        string webMarkdown,
        string? memoryMarkdown,
        string? guidanceMarkdown)
    {
        var sb = new StringBuilder(basePrompt.TrimEnd());
        if (!string.IsNullOrWhiteSpace(guidanceMarkdown))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Global instruction, rules, and moral");
            sb.AppendLine();
            sb.AppendLine(guidanceMarkdown.Trim());
        }

        if (!string.IsNullOrWhiteSpace(libraryMarkdown))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Local library context");
            sb.AppendLine();
            sb.AppendLine(libraryMarkdown.Trim());
        }

        if (!string.IsNullOrWhiteSpace(memoryMarkdown))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Geometric memory");
            sb.AppendLine();
            sb.AppendLine(memoryMarkdown.Trim());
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

    private static void ShrinkToFit(
        ref string target,
        int remaining,
        string a,
        string b,
        string c,
        ref bool truncated)
    {
        int others = CombinedLength(a, b, c);
        int budget = Math.Max(0, remaining - others);
        if (target.Length > budget)
        {
            target = Truncate(target, budget);
            truncated = true;
        }
    }

    private static int CombinedLength(params string[] parts)
    {
        int length = 0;
        int present = 0;
        foreach (string part in parts)
        {
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            length += part.Length;
            present++;
        }

        if (present > 1)
        {
            length += (present - 1) * 2;
        }

        return length;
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
