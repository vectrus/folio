namespace Folio.App;

/// <summary>
/// One input to combine: either a file on disk or already-normalized Markdown
/// from an open tab (e.g. an imported PDF).
/// </summary>
public sealed class CombineSource
{
    private CombineSource(string? path, string? markdown, string title, string displayKey)
    {
        Path = path;
        Markdown = markdown;
        Title = title;
        DisplayKey = displayKey;
    }

    /// <summary>Disk path when combining from a file; null for in-memory tabs.</summary>
    public string? Path { get; }

    /// <summary>Pre-extracted Markdown when combining from an open tab.</summary>
    public string? Markdown { get; }

    /// <summary>Section heading (file base name or tab title).</summary>
    public string Title { get; }

    /// <summary>Stable key for de-duplication in the Combine list UI.</summary>
    public string DisplayKey { get; }

    public bool IsFromPath => !string.IsNullOrWhiteSpace(Path);

    public static CombineSource FromPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = System.IO.Path.GetFullPath(path);
        string fileName = System.IO.Path.GetFileName(full);
        string title = System.IO.Path.GetFileNameWithoutExtension(full);
        return new CombineSource(full, markdown: null, title, displayKey: full);
    }

    public static CombineSource FromMarkdown(string title, string markdown, string? displayKey = null)
    {
        string trimmedTitle = string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim();
        string key = displayKey ?? $"tab:{trimmedTitle}:{markdown.GetHashCode():X8}";
        return new CombineSource(path: null, markdown ?? string.Empty, trimmedTitle, key);
    }
}
