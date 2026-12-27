using Folio.App.Search;
using Xunit;

namespace Folio.Tests.Search;

public sealed class BookSourcesTests
{
    [Fact]
    public async Task Sources_are_searched_side_by_side_and_a_failure_stops_nobody()
    {
        var both = new TaskCompletionSource();
        int started = 0;
        async Task Meet()
        {
            if (Interlocked.Increment(ref started) == 2)
            {
                both.SetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }

        IReadOnlyList<BookSourceResult> places = await BookSources.FindAsync(
            [new Source("Slow", Meet), new Source("Broken", async () => { await Meet(); throw new IOException("No answer."); })],
            new BookSearch([], ["lamp"], "en"), (body, _) => body, _ => { }, default);

        Assert.Equal(["Slow", "Broken"], places.Select(p => p.Name));
        Assert.Equal("The lamp.", Assert.Single(places[0].Books).Passages);
        Assert.Equal("No answer", places[1].Problem);
    }

    [Theory]
    [InlineData("Epictetus \"thief\" lamp", true)]
    [InlineData("citaat Seneca tijd", true)]
    [InlineData("Seneca on time", false)]
    [InlineData("stock quoted price", false)]
    public void Wikiquote_is_for_quotes(string query, bool expected) =>
        Assert.Equal(expected, WebSearchService.AsksForQuote(query));

    private sealed class Source(string name, Func<Task> work) : IBookSource
    {
        public string Name => name;
        public string RightsNote => "Free.";
        public string SearchStatus => name;

        public async Task<IReadOnlyList<BookHit>> SearchAsync(BookSearch search, int count, CancellationToken cancellation)
        {
            await work();
            return [new BookHit("1", "Book", "Author", "en", "https://example.org/1")];
        }

        public Task<BookText?> ReadAsync(BookHit book, CancellationToken cancellation) =>
            Task.FromResult<BookText?>(new BookText(book, "Author", "", "1900", "The lamp."));
    }
}
