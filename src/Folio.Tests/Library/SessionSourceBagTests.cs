using Folio.App;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Library;

public class SessionSourceBagTests
{
    [Fact]
    public void TryAdd_DedupesByUrl_AndFormatsSourcesAndFurtherReading()
    {
        var bag = new SessionSourceBag();
        Assert.True(bag.TryAdd(new SessionSource(
            "Process and Reality",
            SessionSourceKind.File,
            "Whitehead writes about becoming and process.",
            hint: @"C:\books\process.pdf")));
        Assert.False(bag.TryAdd(new SessionSource(
            "Process and Reality copy",
            SessionSourceKind.File,
            "Duplicate path.",
            hint: @"C:\books\process.pdf")));
        Assert.True(bag.TryAdd(new SessionSource(
            "Essay",
            SessionSourceKind.Url,
            "Imported page text.",
            url: "https://example.com/essay")));

        bag.AddFurtherReading(new[]
        {
            new WebSearchHit("Essay", "https://example.com/essay", "A public essay.", "test"),
            new WebSearchHit("Notes", "https://example.com/notes", "Reading notes.", "test"),
        });

        Assert.Equal(2, bag.Sources.Count);
        Assert.Equal(2, bag.FurtherReading.Count);
        string sources = bag.FormatSourcesMarkdown(20_000);
        Assert.Contains("Process and Reality", sources);
        Assert.Contains("Whitehead writes about becoming", sources);
        Assert.Contains("https://example.com/essay", sources);
        string further = bag.FormatFurtherReadingMarkdown();
        Assert.Contains("[Notes](https://example.com/notes)", further);
        Assert.Contains("Do not say a referenced book is missing", sources);
        Assert.Contains("pasted notes", sources);
    }

    [Fact]
    public void TryAdd_KeepsPastedTextAsASessionSource()
    {
        var bag = new SessionSourceBag();
        var pasted = SessionSourceIngest.FromPastedText(
            "Agent briefing",
            "# Extra context\n\nWhitehead treats events as the basic units.",
            saveToMemory: false);
        Assert.NotNull(pasted);
        Assert.Equal(SessionSourceKind.Text, pasted!.Kind);
        Assert.True(bag.TryAdd(pasted));
        Assert.False(bag.TryAdd(SessionSourceIngest.FromPastedText(
            "Same briefing again",
            "# Extra context\n\nWhitehead treats events as the basic units.",
            saveToMemory: false)!));
        Assert.Contains("Whitehead treats events as the basic units", bag.FormatSourcesMarkdown(20_000));
        Assert.Contains("Agent briefing (Text)", bag.FormatSourcesMarkdown(20_000));
        Assert.Equal("Pasted notes", SessionSourceIngest.GuessPastedTitle("   \n"));
        Assert.Equal("Extra context", SessionSourceIngest.GuessPastedTitle("# Extra context\n\nBody."));
    }

    [Fact]
    public void Remove_DropsSourcesAndFurtherReadingFromTheSession()
    {
        var bag = new SessionSourceBag();
        var essay = new SessionSource(
            "Essay",
            SessionSourceKind.Url,
            "Imported page text.",
            url: "https://example.com/essay");
        Assert.True(bag.TryAdd(essay));
        bag.AddFurtherReading(new[]
        {
            new WebSearchHit("Free AI Blog Post Ideas", "https://example.com/blog-ideas", "Unrelated.", "web"),
        });

        Assert.True(bag.RemoveFurtherReading("https://example.com/blog-ideas"));
        Assert.DoesNotContain("blog-ideas", bag.FormatFurtherReadingMarkdown());
        Assert.True(bag.Remove(essay.Id));
        Assert.Empty(bag.Sources);
        Assert.DoesNotContain("https://example.com/essay", bag.FormatFurtherReadingMarkdown());
        Assert.DoesNotContain("Imported page text.", bag.FormatSourcesMarkdown(20_000));
    }

    [Fact]
    public void FormatSourcesMarkdown_GivesEverySourceAShare_WhenALongOneComesFirst()
    {
        var bag = new SessionSourceBag();
        bag.TryAdd(new SessionSource("Long book", SessionSourceKind.Library, new string('a', 50_000), libraryProjectId: "p", libraryItemId: "1"));
        bag.TryAdd(new SessionSource("Second book", SessionSourceKind.Library, "Start of the second. " + new string('b', 50_000), libraryProjectId: "p", libraryItemId: "2", localOnly: true));
        bag.TryAdd(new SessionSource("Short note", SessionSourceKind.Library, "All of the short note.", libraryProjectId: "p", libraryItemId: "3"));

        string sources = bag.FormatSourcesMarkdown(10_000);
        Assert.InRange(sources.Length, 9_500, 10_000);
        Assert.Contains("### Long book", sources);
        Assert.Contains("Start of the second.", sources);
        Assert.Contains(LocalOnlyText.Marker, sources);
        Assert.Contains("All of the short note.", sources);
        Assert.Equal(2, bag.CountShortened(10_000));
        Assert.Equal(0, bag.CountShortened(200_000));
    }

    [Fact]
    public void CombinedSearchText_IncludesAttachedBookTitle()
    {
        var bag = new SessionSourceBag();
        bag.TryAdd(new SessionSource("Alfred North Whitehead", SessionSourceKind.Memory, "Chapter on process."));
        string text = bag.CombinedSearchText("Untitled", "A planning conversation.");
        Assert.Contains("Alfred North Whitehead", text);
        Assert.Contains("Chapter on process.", text);
    }
}
