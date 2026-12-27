using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Search;

namespace Folio.Tests.Ai;

public class RoundContextBuilderTests
{
    [Fact]
    public async Task BuildAsync_WebSearchDisabled_NeverRunsSearch_AndWebMarkdownIsEmpty()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 50_000 };
        bool ranSearch = false;

        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            "Doc title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: false,
            webSearchQueriesText: "ignored",
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store,
            webSearchRunner: (_, _, _) =>
            {
                ranSearch = true;
                return Task.FromResult(new WebSearchResult(
                    Array.Empty<WebSearchHit>(), "should not appear", "unused", Array.Empty<string>()));
            });

        Assert.False(ranSearch);
        Assert.Equal(string.Empty, packed.WebSearchMarkdown);
    }

    [Fact]
    public async Task BuildAsync_WebSearchEnabled_FallsBackToTitle_AndMergesResultIntoPackedContext()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 50_000 };
        IReadOnlyList<string>? capturedQueries = null;
        WebSearchProviderKind capturedKind = default;

        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            "Fallback Title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: true,
            webSearchQueriesText: "   ",
            webSearchProviderKind: WebSearchProviderKind.Brave,
            CancellationToken.None,
            libraryStore: temp.Store,
            webSearchRunner: (kind, queries, _) =>
            {
                capturedKind = kind;
                capturedQueries = queries;
                return Task.FromResult(new WebSearchResult(
                    Array.Empty<WebSearchHit>(),
                    "### Web hits\n- Example",
                    "Web search: 1 result(s) from Fake.",
                    Array.Empty<string>()));
            });

        Assert.Equal(WebSearchProviderKind.Brave, capturedKind);
        Assert.Equal(new[] { "Fallback Title" }, capturedQueries);
        Assert.Contains("Example", packed.WebSearchMarkdown);
        Assert.Contains("Web search attached", packed.StatusSummary);
        Assert.Contains("Web search: 1 result(s)", packed.StatusSummary);
    }

    [Fact]
    public async Task BuildAsync_WebSearchWarnings_OnlySurfaceWhenIncludeWebSearchWarningsIsTrue()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 50_000 };

        RoundContextBuilder.WebSearchRunner runner = (_, _, _) => Task.FromResult(new WebSearchResult(
            Array.Empty<WebSearchHit>(),
            "hit",
            "Web search: 1 result(s) from Fake.",
            new[] { "Tavily: rate limited." }));

        var withWarnings = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: true,
            webSearchQueriesText: "q",
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            includeWebSearchWarnings: true,
            libraryStore: temp.Store,
            webSearchRunner: runner);

        var withoutWarnings = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: true,
            webSearchQueriesText: "q",
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            includeWebSearchWarnings: false,
            libraryStore: temp.Store,
            webSearchRunner: runner);

        Assert.Contains("Tavily: rate limited.", withWarnings.StatusSummary);
        Assert.DoesNotContain("Tavily: rate limited.", withoutWarnings.StatusSummary);
    }

    [Fact]
    public async Task BuildAsync_LibraryAttachOn_IncludesLibraryMarkdown_AttachOff_Omits()
    {
        using var temp = TempLibrary.Create();
        var project = temp.Store.CreateProject("Context");
        temp.Store.AddMarkdownItem(project.Id, "Note", new string('n', 500), LibraryItemKind.Source);

        var settings = new AppSettings { MaxInputCharacters = 50_000 };

        var attached = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            "Document body.",
            attachLibrary: true,
            attachProjectId: project.Id,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: false,
            webSearchQueriesText: null,
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store);

        var detached = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: project.Id,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: false,
            webSearchQueriesText: null,
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store);

        Assert.False(string.IsNullOrWhiteSpace(attached.LibraryMarkdown));
        Assert.Contains("Library context attached", attached.StatusSummary);
        Assert.Equal(string.Empty, detached.LibraryMarkdown);
    }

    [Fact]
    public async Task BuildAsync_TightCharacterBudget_TruncatesWebSearch_ButKeepsDocumentWhole()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 10_000 };
        string document = new string('d', 7_000);

        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            document,
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: true,
            webSearchEnabled: true,
            webSearchQueriesText: "query",
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store,
            webSearchRunner: (_, _, _) => Task.FromResult(new WebSearchResult(
                Array.Empty<WebSearchHit>(),
                new string('w', 5_000),
                "Web search: plenty of hits.",
                Array.Empty<string>())));

        Assert.True(packed.WebTruncated);
        Assert.Contains("(truncated)", packed.StatusSummary);
        Assert.True(packed.WebSearchMarkdown.Length < 5_000);
    }

    [Fact]
    public async Task BuildAsync_SessionSourcesAndFurtherReading_ArePacked()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 50_000 };

        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            "Document body.",
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: false,
            webSearchQueriesText: null,
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store,
            sessionSourcesMarkdown: "### Process and Reality\n\nWhitehead text.",
            furtherReadingMarkdown: "- [Notes](https://example.com/notes)");

        Assert.Contains("Whitehead text", packed.SessionSourcesMarkdown);
        Assert.Contains("https://example.com/notes", packed.FurtherReadingMarkdown);
        Assert.Contains("Session sources attached", packed.StatusSummary);
        Assert.Contains("Further reading attached", packed.StatusSummary);
    }

    [Fact]
    public async Task BuildAsync_PackDocumentMarkdownOverride_IsPackedInsteadOfDocumentMarkdown()
    {
        using var temp = TempLibrary.Create();
        var settings = new AppSettings { MaxInputCharacters = 10_000 };
        // Larger than MaxInputCharacters: PromptContextPacker.Pack throws if this ever
        // reaches it as the "document" instead of the small override (Blog's fallback case).
        string oversizedDocument = new string('x', 20_000);

        var packed = await RoundContextBuilder.BuildAsync(
            settings,
            "Title",
            oversizedDocument,
            attachLibrary: false,
            attachProjectId: null,
            attachItemIds: null,
            includeMemory: false,
            includeGuidance: false,
            webSearchEnabled: false,
            webSearchQueriesText: null,
            webSearchProviderKind: WebSearchProviderKind.Both,
            CancellationToken.None,
            libraryStore: temp.Store,
            packDocumentMarkdown: "short brief text");

        Assert.NotNull(packed);
    }

    private sealed class TempLibrary : IDisposable
    {
        public string Root { get; }
        public LibraryStore Store { get; }

        private TempLibrary(string root)
        {
            Root = root;
            Store = new LibraryStore(root);
            Store.EnsureInitialized();
        }

        public static TempLibrary Create() =>
            new(Path.Combine(Path.GetTempPath(), "Folio-rcb-" + Guid.NewGuid().ToString("N")));

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
