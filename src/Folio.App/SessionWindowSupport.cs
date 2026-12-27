using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.App;

internal static class SessionWindowSupport
{
    public static void RefreshSourceList(ListBox list, SessionSourceBag bag)
    {
        list.ItemsSource = null;
        list.ItemsSource = bag.Sources.ToList();
        list.DisplayMemberPath = nameof(SessionSource.DisplayLabel);
    }

    public const string SearchProviderTip =
        "Both searches the web and scholarly articles, but not books. Articles searches scholarly articles only. " +
        "Books reads books and gives the passages that fit. That takes longer, and the first time Folio also downloads a catalogue.";

    /// <summary>Lists the places to search. Both stays the choice until the person takes another.</summary>
    public static void FillSearchProviders(ComboBox combo, AppSettings settings)
    {
        combo.Items.Clear();
        if (settings.HasTavilyKey())
        {
            combo.Items.Add(WebSearchProviderKind.Tavily);
        }

        if (settings.HasBraveKey())
        {
            combo.Items.Add(WebSearchProviderKind.Brave);
        }

        // Articles and Both also work without a key.
        combo.Items.Add(WebSearchProviderKind.Articles);
        combo.Items.Add(WebSearchProviderKind.Books);
        combo.Items.Add(WebSearchProviderKind.Both);
        combo.SelectedIndex = combo.Items.Count - 1;
        combo.ToolTip = SearchProviderTip;
        ToolTipService.SetShowOnDisabled(combo, true);
    }

    /// <summary>Lets the person choose library documents that both models then read in full.</summary>
    public static IReadOnlyList<SessionSource> PickLibrarySources(Window owner, string? projectId = null)
    {
        var dialog = new DocumentPickDialog(
            "Add from the library",
            "The models read the text of the documents you choose. They are in your library already, so nothing is copied.",
            several: true,
            projectId: projectId)
        {
            Owner = owner,
        };
        return dialog.ShowDialog() == true ? dialog.Picked.Select(p => p.ToSource()).ToList() : [];
    }

    public static int SourceBudget(AppSettings settings) =>
        Math.Max(2_000, settings.ClampMaxInputCharacters() / 3);

    /// <summary>Says what happened after adding sources, also when nothing was added or not all of it fits.</summary>
    public static string AddedStatus(string status, int asked, int added, SessionSourceBag bag)
    {
        if (asked > 0 && added == 0)
        {
            return "Nothing added: already in the list, or without text.";
        }

        int budget = SourceBudget(AppSettings.Load());
        int shortened = bag.CountShortened(budget);
        string text = added < asked ? $"{status} {asked - added} skipped: already in the list, or without text." : status;
        return shortened == 0
            ? text
            : $"{text} {shortened} of {bag.Sources.Count} sources are too long to read in full; each keeps its first part. " +
              "Choose fewer sources, or raise Max input characters in Settings.";
    }

    public static void RefreshFurtherReadingList(ListBox list, SessionSourceBag bag)
    {
        list.ItemsSource = null;
        list.ItemsSource = bag.FurtherReading
            .Select(hit => new FurtherReadingChoice(hit))
            .ToList();
        list.DisplayMemberPath = nameof(FurtherReadingChoice.DisplayLabel);
    }

    public static IReadOnlyList<SessionSource> SelectedSources(ListBox list) =>
        list.SelectedItems.OfType<SessionSource>().ToList();

    public static IReadOnlyList<WebSearchHit> SelectedFurtherReading(ListBox list) =>
        list.SelectedItems.OfType<FurtherReadingChoice>().Select(choice => choice.Hit).ToList();

    public static string RefreshMemoryMarkdown(
        AppSettings settings,
        string queryText,
        string? mentionText,
        bool includeMemory,
        MemoryReach? reach = null)
    {
        if (!includeMemory)
        {
            return string.Empty;
        }

        var store = LibraryStore.FromSettings(settings);
        var query = GeometricMemoryStore.ForLibrary(store).Query(
            store,
            queryText,
            Math.Max(2_000, settings.ClampMaxInputCharacters() / 4),
            topK: reach?.Passages ?? GeometricMemoryStore.DefaultTopK,
            excludeNodeIds: reach?.NodesToSkip(store),
            excludeProjectIds: store.ListPrivateProjectIds(),
            mentionText: mentionText,
            excerptChars: reach?.PassageCharacters ?? 420);
        return query.Markdown ?? string.Empty;
    }

    public static Task<string> RefreshMemoryMarkdownAsync(
        AppSettings settings,
        string queryText,
        string? mentionText,
        bool includeMemory,
        CancellationToken cancellationToken = default,
        MemoryReach? reach = null) =>
        Task.Run(
            () => RefreshMemoryMarkdown(settings, queryText, mentionText, includeMemory, reach),
            cancellationToken);

    public static void OpenFurtherReading(Window owner, ListBox list)
    {
        if (list.SelectedItem is not FurtherReadingChoice choice || string.IsNullOrWhiteSpace(choice.Hit.Url))
        {
            MessageBox.Show(owner, "Select a further-reading link first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            if (!ExternalLinks.TryOpen(choice.Hit.Url))
            {
                throw new InvalidOperationException("Folio opens web addresses only: " + choice.Hit.Url);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public static async Task<SessionSource?> AddFurtherReadingAsSourceAsync(
        Window owner,
        ListBox list,
        bool saveToMemory)
    {
        if (list.SelectedItem is not FurtherReadingChoice choice || string.IsNullOrWhiteSpace(choice.Hit.Url))
        {
            MessageBox.Show(owner, "Select a further-reading link first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }

        return await SessionSourceIngest.FromHitAsync(owner, choice.Hit, saveToMemory);
    }

    internal sealed class FurtherReadingChoice
    {
        public FurtherReadingChoice(WebSearchHit hit)
        {
            Hit = hit;
        }

        public WebSearchHit Hit { get; }

        public string DisplayLabel =>
            string.IsNullOrWhiteSpace(Hit.Title) ? Hit.Url : $"{Hit.Title}  ·  {Hit.Url}";
    }
}
