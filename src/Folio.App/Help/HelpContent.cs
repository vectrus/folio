using System.IO;
using System.Reflection;

namespace Folio.App.Help;

/// <summary>One help page. Markdown is empty for the setup check, which is a live page.</summary>
public sealed record HelpTopic(string Id, string Title, string Markdown)
{
    public bool Matches(string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            Markdown.Contains(word, StringComparison.CurrentCultureIgnoreCase));
}

/// <summary>Help pages are Markdown files in Help/Topics, built into Folio so they work offline.</summary>
public static class HelpContent
{
    public const string SetupId = "setup";
    public const string FirstId = "getting-started";

    private static readonly (string Id, string Title)[] Order =
    [
        (FirstId, "Getting started"),
        (SetupId, "Setup check"),
        ("importing", "Import and export"),
        ("ocr", "Scanned PDFs (OCR)"),
        ("ollama", "Local AI with Ollama"),
        ("models", "Models and keys"),
        ("sessions", "Research and writing"),
        ("voice", "Style and voice"),
        ("library", "Library and memory"),
        ("shortcuts", "Keyboard shortcuts"),
        ("troubleshooting", "Troubleshooting"),
        ("about", "About Folio"),
    ];

    private static readonly Lazy<IReadOnlyList<HelpTopic>> All = new(() =>
        Order.Select(o => new HelpTopic(o.Id, o.Title, Read(o.Id))).ToList());

    public static IReadOnlyList<HelpTopic> Topics => All.Value;

    public static HelpTopic Get(string? id) => Topics.FirstOrDefault(t => t.Id == id) ?? Topics[0];

    /// <summary>The page that belongs to the window in which F1 was pressed.</summary>
    public static string TopicFor(string windowTypeName) => windowTypeName switch
    {
        "SettingsWindow" => "models",
        "ImportUrlDialog" or "ImportProgressWindow" or "ConvertDialog" or "CombineDialog" => "importing",
        "ResearchWindow" or "RedTeamWindow" or "SummarizeWindow" or "DiscussWindow" or "BlogWindow"
            or "SelectionAssistWindow" or "QuickNoteWindow" or "FolioSkillWindow" or "ContinueResearchDialog" => "sessions",
        "VoiceWindow" or "ReadAloudWindow" => "voice",
        "LibraryWindow" or "MemoryWindow" or "MemoryAnalyzeWindow" or "GuidanceWindow" or "SaveToLibraryDialog"
            or "SaveWithLibraryDialog" or "LibraryAttachDialog" => "library",
        _ => FirstId,
    };

    private static string Read(string id)
    {
        if (id == SetupId)
        {
            // Not shown; makes the page findable by search.
            return "install installed download missing dependencies Python OCRmyPDF Tesseract Ghostscript Marker Ollama Pandoc MiKTeX WebView2";
        }

        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Folio.Help.{id}.md")
                              ?? throw new InvalidOperationException($"Help page '{id}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("{version}", AppInfo.Version, StringComparison.Ordinal);
    }
}
