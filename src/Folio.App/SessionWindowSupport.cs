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
        bool includeMemory)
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
            excludeProjectIds: store.ListPrivateProjectIds(),
            mentionText: mentionText);
        return query.Markdown ?? string.Empty;
    }

    public static Task<string> RefreshMemoryMarkdownAsync(
        AppSettings settings,
        string queryText,
        string? mentionText,
        bool includeMemory,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () => RefreshMemoryMarkdown(settings, queryText, mentionText, includeMemory),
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

        return await SessionSourceIngest.IngestUrlAsync(owner, choice.Hit.Url, choice.Hit.Title, saveToMemory);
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
