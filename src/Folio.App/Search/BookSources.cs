using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Search;

/// <summary>A book that may hold the original text, and words that the passage in it may have.</summary>
public sealed record BookWish(string Author, string Title, string Words);

/// <param name="Queries">Search words. A source that sends them away uses only these, never the wishes' passages.</param>
/// <param name="Language">The language of the person, such as "nl".</param>
public sealed record BookSearch(IReadOnlyList<BookWish> Wishes, IReadOnlyList<string> Queries, string Language)
{
    /// <summary>Everything that a fitting passage may contain.</summary>
    public string Words => string.Join(' ', Wishes.Select(w => w.Words).Concat(Queries));
}

/// <param name="Id">What the source needs to read it.</param>
/// <param name="Url">The page for people. Folio links to it.</param>
public sealed record BookHit(string Id, string Title, string Authors, string Language, string Url);

/// <summary>The text of one book, without the notices of the source around it.</summary>
public sealed record BookText(BookHit Book, string Author, string Translator, string Edition, string Body);

/// <summary>One place with books that Folio can search and read by a route that the place permits.</summary>
public interface IBookSource
{
    string Name { get; }

    /// <summary>What a person may do with the text, in one or two plain sentences.</summary>
    string RightsNote { get; }

    /// <summary>Shown while Folio searches. It names a first download and its size.</summary>
    string SearchStatus { get; }

    Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation);

    /// <summary>Null when the text cannot be read. The body is the whole text, so a quote can be looked up in it.</summary>
    Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation);
}

/// <summary>The passages of one book that fit a search.</summary>
public sealed record BookPassages(IBookSource Source, BookText Text, string Passages)
{
    public string Title => $"{Text.Book.Title}, {(Text.Author.Length > 0 ? Text.Author : Text.Book.Authors)}";

    public string Edition => string.Join(", ", new[]
    {
        Text.Translator.Length > 0 ? "translated by " + Text.Translator : string.Empty,
        Text.Edition,
        Source.Name,
    }.Where(p => p.Length > 0));

    public string Markdown => $"# {Title}\n\n{Edition}. Passages from the book, not the whole text.\n\n{Passages}";
}

/// <param name="Problem">Why this source gave nothing. Empty when it answered.</param>
public sealed record BookSourceResult(string Name, IReadOnlyList<BookPassages> Books, string Problem);

/// <summary>Every place with books, searched in one go.</summary>
public static class BookSources
{
    private const int BooksPerSource = 3;

    /// <summary>One line for each source.</summary>
    public static IReadOnlyList<IBookSource> Create() =>
    [
        GutenbergLibrary.Create(),
        DbnlLibrary.Create(),
        new WikisourceLibrary(),
        OapenLibrary.Create(),
    ];

    /// <summary>
    /// Searches the sources side by side, because some of them are slow. One that does not answer does not stop the others.
    /// </summary>
    /// <param name="choose">Takes the fitting passages from a whole text.</param>
    public static async Task<IReadOnlyList<BookSourceResult>> FindAsync(
        IReadOnlyList<IBookSource> sources,
        BookSearch search,
        Func<string, string, string> choose,
        Action<string> onStatus,
        CancellationToken cancellation) =>
        await Task.WhenAll(sources.Select(source => FindInAsync(source, search, choose, onStatus, cancellation)));

    private static async Task<BookSourceResult> FindInAsync(
        IBookSource source, BookSearch search, Func<string, string, string> choose, Action<string> onStatus, CancellationToken cancellation)
    {
        var books = new List<BookPassages>();
        try
        {
            onStatus(source.SearchStatus);
            foreach (BookHit book in await source.SearchAsync(search, BooksPerSource, cancellation))
            {
                onStatus($"Reading \"{book.Title}\" from {source.Name}…");
                if (await source.ReadAsync(book, cancellation) is { } text)
                {
                    books.Add(new BookPassages(source, text, await Task.Run(() => choose(text.Body, search.Words), cancellation)));
                }
            }

            return new BookSourceResult(source.Name, books, string.Empty);
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            CrashLog.Write("BookSources.FindAsync " + source.Name, ex);
            return new BookSourceResult(source.Name, books, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// Ranks a catalogue on this computer: first the books that the wishes name, then those that match the search words.
    /// </summary>
    public static IReadOnlyList<T> Rank<T>(
        IEnumerable<T> catalog, Func<T, (string Title, string Authors, string Subjects, string Language)> describe, BookSearch search, int count)
    {
        var wanted = search.Wishes.Select(w => (Author: Words(w.Author), Title: Words(w.Title))).Where(w => w.Title.Count > 0).ToList();
        var asked = search.Queries.Select(Words).Where(q => q.Count >= 2).ToList();
        var found = new List<(T Book, string Key, double Score)>();
        foreach (T book in catalog)
        {
            var (name, writers, subjects, language) = describe(book);
            HashSet<string> title = Words(name);
            HashSet<string> authors = Words(writers);
            double best = 0;
            foreach (var (author, wish) in wanted)
            {
                double inTitle = Share(wish, title);
                double inAuthor = Share(author, authors);
                if (author.Count > 0 ? inAuthor >= 0.5 && inTitle >= 0.34 : inTitle >= 0.75)
                {
                    // A title that says much more is often a commentary or a collection.
                    best = Math.Max(best, 3 + 2 * inTitle + inAuthor + Share(title, wish));
                }
            }

            if (best == 0 && asked.Count > 0)
            {
                HashSet<string> all = [.. title, .. authors, .. Words(subjects)];
                double share = asked.Max(q => Share(q, all));
                best = share >= 0.6 ? share : 0;
            }

            if (best > 0)
            {
                found.Add((book, name.ToLowerInvariant() + "|" + writers, best + (language == search.Language ? 0.3 : language == "en" ? 0.2 : 0)));
            }
        }

        // OrderBy keeps the order of the catalogue for equal scores.
        return found.OrderByDescending(f => f.Score).DistinctBy(f => f.Key).Take(count).Select(f => f.Book).ToList();
    }

    private static double Share(HashSet<string> wanted, HashSet<string> present) =>
        wanted.Count == 0 ? 0 : (double)wanted.Count(present.Contains) / wanted.Count;

    private static HashSet<string> Words(string text)
    {
        string plain = string.Concat(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return Regex.Matches(plain.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}").Select(m => m.Value)
            .Where(w => w is not ("the" or "and" or "van" or "het" or "een" or "der" or "den" or "des" or "les" or "von" or "with" or "from"))
            .ToHashSet(StringComparer.Ordinal);
    }
}
