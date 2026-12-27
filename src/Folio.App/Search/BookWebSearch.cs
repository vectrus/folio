using System.Globalization;
using System.Text;
using Folio.App.Ai;

namespace Folio.App.Search;

/// <summary>Every place with books, searched for a round or a list of links. The result has the shape of web results.</summary>
public static class BookWebSearch
{
    private const int RoomPerBook = 6_000;
    private const int RoomForAll = 24_000;

    internal static IReadOnlyList<IBookSource>? SourcesForTests { get; set; }

    /// <param name="room">The most characters that the passages of all books together may take in the result.</param>
    public static async Task<WebSearchResult> SearchAsync(
        IReadOnlyList<string> queries, int room, Action<string>? onStatus, CancellationToken cancellation)
    {
        if (queries.Count == 0)
        {
            return new WebSearchResult([], string.Empty, "No search queries.", []);
        }

        // Catalogues do not search for a single word, but it can be the title of a book.
        List<BookWish> titles = queries.Select(q => q.Trim()).Where(q => !q.Contains(' ')).Select(q => new BookWish(string.Empty, q, string.Empty)).ToList();
        var search = new BookSearch(titles, queries, CultureInfo.CurrentCulture.TwoLetterISOLanguageName);
        IReadOnlyList<BookSourceResult> places = await BookSources.FindAsync(
            SourcesForTests ?? BookSources.Create(),
            search,
            (body, words) => BlogSupportFinder.Relevant(body, words, RoomPerBook),
            onStatus ?? (_ => { }),
            cancellation);
        places = places.Select(p => p with { Books = p.Books.Where(b => !string.IsNullOrWhiteSpace(b.Passages)).ToList() }).ToList();

        // One book from each place in turn, so a shortened prompt does not lose a whole place.
        List<BookPassages> books = places
            .SelectMany(p => p.Books.Select((book, turn) => (book, turn)))
            .OrderBy(b => b.turn)
            .Select(b => b.book)
            .DistinctBy(b => b.Text.Book.Url + "|" + b.Title)
            .ToList();
        int each = Math.Min(RoomPerBook, Math.Min(room, RoomForAll) / Math.Max(1, books.Count));
        return new WebSearchResult(
            books.Select(b => new WebSearchHit(b.Title, b.Text.Book.Url, $"{b.Edition}. {b.Source.RightsNote}", b.Source.Name) { BookText = b.Markdown }).ToList(),
            Format(queries, books, b => BlogSupportFinder.Relevant(b.Passages, search.Words, each)),
            Describe(places),
            []);
    }

    private static string Format(IReadOnlyList<string> queries, List<BookPassages> books, Func<BookPassages, string> passages)
    {
        if (books.Count == 0)
        {
            return WebSearchService.FormatMarkdown(queries, []);
        }

        var text = new StringBuilder("Queries:\n");
        text.AppendJoin('\n', queries.Select(q => "- " + q));
        text.Append("\n\nPassages from books that Folio read. They are parts of a book, not its whole text.");
        for (int i = 0; i < books.Count; i++)
        {
            BookPassages book = books[i];
            text.Append($"\n\n### {i + 1}. {book.Title}\n\n{book.Edition}\nURL: {book.Text.Book.Url}\nRights: {book.Source.RightsNote}\n\n{passages(book)}");
        }

        return text.ToString();
    }

    /// <summary>Names every place, also one that failed or found nothing, with what the person can do next.</summary>
    private static string Describe(IReadOnlyList<BookSourceResult> places)
    {
        int found = places.Sum(p => p.Books.Count);
        bool failed = places.Any(p => p.Problem.Length > 0);
        string said = "Books: " + string.Join("; ", places.Select(p =>
            p.Problem.Length > 0 ? $"{p.Name} did not work ({p.Problem})" + (p.Books.Count > 0 ? $" after {p.Books.Count} found" : string.Empty)
            : p.Books.Count > 0 ? $"{p.Books.Count} from {p.Name}"
            : $"nothing in {p.Name}")) + ".";
        return said + (found, failed) switch
        {
            (0, _) => " Try other words, such as a title, or an author with a word from the title. Or choose another provider.",
            (_, true) => " You can search again later for the rest.",
            _ => string.Empty,
        };
    }
}
