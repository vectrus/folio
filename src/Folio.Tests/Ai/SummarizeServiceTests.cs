using Folio.App;
using Folio.App.Ai;
using Folio.App.Ingest;

namespace Folio.Tests.Ai;

public class SummarizeServiceTests
{
    [Fact]
    public async Task SummarizeAsync_SmallInput_UsesTwoModelCalls_AndStructuredNotes()
    {
        var fake = new CountingAiClient();
        var settings = new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelBProvider = AiProvider.OpenAi,
        };

        var service = new SummarizeService(settings, (_, _) => fake);
        string source = "Enough non-whitespace markdown body text for summarize capability threshold here.";

        SummarizeResult result = await service.SummarizeAsync(
            "Sample Doc",
            source,
            maxInputCharacters: 20_000,
            moralMarkdown: "Whose interest does this serve?");

        Assert.Equal(2, result.ModelCallCount);
        Assert.False(result.UsedChunking);
        Assert.Equal(1, result.ChunkCount);
        Assert.Contains("# Summary: Sample Doc", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("## Summary (Model A)", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("## Fact-check (Model B)", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Global moral: included", result.Markdown, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(result.SummaryBody));
        Assert.False(string.IsNullOrWhiteSpace(result.VerificationBody));
        Assert.Equal(2, fake.CompleteCallCount);
    }

    [Fact]
    public async Task SummarizeAsync_OversizedInput_TriggersChunking_MoreThanTwoCalls()
    {
        var fake = new CountingAiClient();
        var settings = new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelBProvider = AiProvider.OpenAi,
        };

        // Force tiny budget so a moderate document chunk-maps.
        const int maxInput = 800;
        string source = string.Join(
            "\n\n",
            Enumerable.Range(1, 40).Select(i =>
                $"Section {i}: " + new string('x', 80) + " important fact number " + i + "."));

        Assert.True(source.Length > maxInput);

        var service = new SummarizeService(settings, (_, _) => fake);
        SummarizeResult result = await service.SummarizeAsync(
            "Long Doc",
            source,
            maxInputCharacters: maxInput,
            moralMarkdown: "Whose interest does this serve?");

        Assert.True(result.UsedChunking);
        Assert.True(result.ChunkCount > 1);
        Assert.True(result.ModelCallCount > 2, $"Expected map+reduce+verify (>2), got {result.ModelCallCount}");
        Assert.Equal(result.ModelCallCount, fake.CompleteCallCount);
        Assert.Contains("chunked map-reduce", result.Markdown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SummarizeAsync_EmptyInput_DoesNotCallAi()
    {
        var fake = new CountingAiClient();
        var settings = new AppSettings();
        var service = new SummarizeService(settings, (_, _) => fake);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SummarizeAsync("Empty", "   \n\t  ", maxInputCharacters: 5_000));

        Assert.Equal(0, fake.CompleteCallCount);
    }

    [Fact]
    public async Task IncapableYouTube_IsBlockedBeforeSummarizeAi()
    {
        var youtube = new StubYoutube(YoutubeTranscriptResult.Fail(YouTubeUrlParser.NoCaptionsMessage));
        DocumentIngestResult ingest = await UrlIngestService.IngestAsync(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            youtube: youtube);

        Assert.False(ingest.Success);

        var fake = new CountingAiClient();
        var service = new SummarizeService(new AppSettings(), (_, _) => fake);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SummarizeAsync(
                "YT",
                ingest.Markdown ?? string.Empty,
                maxInputCharacters: 5_000));

        Assert.Equal(0, fake.CompleteCallCount);
    }

    [Fact]
    public async Task SummarizeAsync_AlwaysSendsMoralToBothModels()
    {
        var fake = new CapturingAiClient();
        var settings = new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelBProvider = AiProvider.OpenAi,
        };
        var service = new SummarizeService(settings, (_, _) => fake);
        string source = "Enough non-whitespace markdown body text for summarize capability threshold here.";

        await service.SummarizeAsync(
            "Moral Doc",
            source,
            maxInputCharacters: 20_000,
            moralMarkdown: "Whose interest does this serve?");

        Assert.Equal(2, fake.UserPrompts.Count);
        Assert.All(fake.UserPrompts, prompt => Assert.Contains("Whose interest does this serve?", prompt));
        Assert.All(fake.UserPrompts, prompt => Assert.Contains("## Global moral", prompt));
    }

    [Fact]
    public void TextChunker_SplitsUnderBudget()
    {
        string text = string.Join("\n\n", Enumerable.Range(0, 20).Select(i => $"Para {i} " + new string('a', 40)));
        IReadOnlyList<string> chunks = TextChunker.Split(text, chunkSize: 120, overlap: 20);
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 120 + 5)); // trim may shorten; never much over
    }

    private sealed class CountingAiClient : IAiClient
    {
        public int CompleteCallCount { get; private set; }

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            CompleteCallCount++;
            bool verify = systemPrompt.Contains("fact-checking", StringComparison.OrdinalIgnoreCase)
                          || userPrompt.Contains("Fact-check", StringComparison.OrdinalIgnoreCase);
            string body = verify
                ? "### Corrections\n- None\n\n### Supported claims\n- Ok\n\n### Gaps\n- None\n\n### Confidence\nHigh"
                : "### Overview\nFake overview.\n\n### Key points\n- Point one\n\n### Notable details\n- Detail\n\n### Open questions\n- None";
            return Task.FromResult(body);
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["fake-model"]);
    }

    private sealed class CapturingAiClient : IAiClient
    {
        public List<string> UserPrompts { get; } = [];

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            UserPrompts.Add(userPrompt);
            bool verify = systemPrompt.Contains("fact-checking", StringComparison.OrdinalIgnoreCase)
                          || userPrompt.Contains("Fact-check", StringComparison.OrdinalIgnoreCase);
            string body = verify
                ? "### Corrections\n- None\n\n### Supported claims\n- Ok\n\n### Gaps\n- None\n\n### Confidence\nHigh"
                : "### Overview\nFake overview.\n\n### Key points\n- Point one\n\n### Notable details\n- Detail\n\n### Open questions\n- None";
            return Task.FromResult(body);
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["fake-model"]);
    }

    private sealed class StubYoutube(YoutubeTranscriptResult result) : IYoutubeTranscriptProvider
    {
        public Task<YoutubeTranscriptResult> TryGetTranscriptAsync(
            string videoId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }
}
