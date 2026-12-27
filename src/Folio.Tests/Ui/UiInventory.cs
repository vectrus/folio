using System.Text.Json;
using System.Text.RegularExpressions;

namespace Folio.Tests.Ui;

internal static class UiInventory
{
    private static readonly Regex NameRegex = new(@"x:Name=""([A-Za-z_][A-Za-z0-9_]*)""", RegexOptions.Compiled);
    private static readonly Regex HandlerRegex = new(
        @"\b(?:Click|SelectionChanged|TextChanged|PreviewKeyDown|KeyDown|Closing|Loaded|MouseDoubleClick|Checked|Unchecked|DropDownClosed|LostFocus|GotFocus|SizeChanged|RequestNavigate|ScrollChanged|MouseLeftButtonUp|PreviewMouseLeftButtonDown)=""([A-Za-z_][A-Za-z0-9_]*)""",
        RegexOptions.Compiled);

    internal static string FindAppDirectory()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++)
        {
            string candidate = Path.Combine(dir, "src", "Folio.App");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }

        string fallback = @"c:\Users\juliu\Documents\projects\mdreader\src\Folio.App";
        if (Directory.Exists(fallback))
        {
            return fallback;
        }

        throw new DirectoryNotFoundException("Folio.App sources were not found.");
    }

    internal static string BaselinePath()
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "Ui", "inventory-baseline.json");
        if (File.Exists(beside))
        {
            return beside;
        }

        string repo = Path.Combine(FindAppDirectory(), "..", "Folio.Tests", "Ui", "inventory-baseline.json");
        return Path.GetFullPath(repo);
    }

    internal static InventoryDocument LoadBaseline()
    {
        string json = File.ReadAllText(BaselinePath());
        return JsonSerializer.Deserialize<InventoryDocument>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException("Inventory baseline is empty.");
    }

    internal static HashSet<string> CollectNames(string appDirectory)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(appDirectory, "*.xaml", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file).Equals("App.xaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Match match in NameRegex.Matches(File.ReadAllText(file)))
            {
                names.Add(match.Groups[1].Value);
            }
        }

        return names;
    }

    internal static HashSet<string> CollectHandlers(string appDirectory)
    {
        var handlers = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(appDirectory, "*.xaml", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file).Equals("App.xaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Match match in HandlerRegex.Matches(File.ReadAllText(file)))
            {
                handlers.Add(match.Groups[1].Value);
            }
        }

        return handlers;
    }

    internal static HashSet<string> CollectMainWindowClicks(string xaml)
    {
        var clicks = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(xaml, @"Click=""([A-Za-z_][A-Za-z0-9_]*)"""))
        {
            clicks.Add(match.Groups[1].Value);
        }

        return clicks;
    }

    internal static IReadOnlyList<string> Missing(IEnumerable<string> required, HashSet<string> present) =>
        required.Where(item => !present.Contains(item)).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();

    internal sealed class InventoryDocument
    {
        public List<InventoryWindow> Windows { get; set; } = [];
    }

    internal sealed class InventoryWindow
    {
        public string File { get; set; } = "";
        public List<string> Names { get; set; } = [];
        public List<string> Handlers { get; set; } = [];
    }
}
