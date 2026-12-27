using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ai;

public class BlogPostServiceTests
{
    [Fact]
    public void OpeningSession_DoesNotCallAModel()
    {
        var fake = new ScriptedClient("unused");
        var service = NewService(factory: fake);

        Assert.Equal(0, fake.CompleteCallCount);
        Assert.Empty(service.Turns);
        Assert.False(service.OpeningRoundComplete);
    }

    [Fact]
    public void EmptyDocumentAndBrief_RefuseWithoutCallingAModel()
    {
        Assert.Equal(BlogVoice.EmptyStartRefusal, BlogPostService.RefuseIfCannotStart("  ", ""));
        Assert.Null(BlogPostService.RefuseIfCannotStart("", "Write about the workbench."));
        Assert.Null(BlogPostService.RefuseIfCannotStart("# Notes", ""));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            NewService(documentMarkdown: "  ", brief: " "));
        Assert.Equal(BlogVoice.EmptyStartRefusal, ex.Message);
    }

    [Fact]
    public void VoiceProfile_MatchesTheBookAndBlogRules()
    {
        string dutch = BlogVoice.DefaultProfile("nl");
        string english = BlogVoice.DefaultProfile("en");

        Assert.Contains("filosoof", dutch);
        Assert.Contains("natuurkundige", dutch);
        Assert.Contains("Epictetus", dutch);
        Assert.Contains("Vragen aan Julius", dutch);
        Assert.Contains("Plato, de Griekse filosoof", dutch);
        Assert.Contains("aan een dood paard trekken", dutch);
        Assert.Contains("philosopher", english);
        Assert.Contains("physicist", english);
        Assert.Contains("Questions for Julius", english);
        Assert.Contains("ridicule the author", english);
    }

    [Fact]
    public void PrimaryPrompt_AsksForVoiceSourcesAndAuthorExamples()
    {
        var service = NewService();
        string prompt = service.BuildPrimaryUserPrompt();

        Assert.Contains("## Voice profile", prompt);
        Assert.Contains("Do not invent them", prompt);
        Assert.Contains("ask Julius", prompt);
        Assert.Contains("Introduce every named person", prompt);
        Assert.Contains("Whose interest does this serve?", prompt);
        Assert.Contains("Make no bold claims", prompt);
    }

    [Fact]
    public void PrimaryPrompt_KeepsSuppliedAuthorExamples()
    {
        var service = NewService(authorExamples: "The LED on the workbench still pleases me.");
        string prompt = service.BuildPrimaryUserPrompt();

        Assert.Contains("The LED on the workbench still pleases me.", prompt);
        Assert.DoesNotContain("No personal examples were supplied", prompt);
        Assert.True(service.HasAuthorExamples);
    }

    [Fact]
    public async Task OpeningRound_CallsAThenB_AndMarksUnpublished()
    {
        var fake = new ScriptedClient(
            "Ik denk dat de werkbank een betere analogie is.",
            "Introducties kloppen. Geen verzonnen URL.");
        var service = NewService(factory: fake);

        await service.RunPrimaryDraftAsync();
        Assert.Equal(1, fake.CompleteCallCount);
        Assert.False(service.OpeningRoundComplete);

        await service.RunVerificationPassAsync();
        Assert.Equal(2, fake.CompleteCallCount);
        Assert.True(service.OpeningRoundComplete);
        Assert.Contains("blog post", fake.LastSystemPrompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("named people", fake.LastUserPrompt);

        string notes = service.BuildNotesMarkdown();
        Assert.Contains("# Blog draft:", notes);
        Assert.Contains("Mode: Blog draft", notes);
        Assert.Contains("unpublished draft", notes);
        Assert.Contains("Global moral: included", notes);
        Assert.Contains("Author examples: not supplied", notes);
        Assert.Contains("Ik denk dat de werkbank", notes);
    }

    [Fact]
    public async Task EmptyFollowUp_StartsNothing()
    {
        var fake = new ScriptedClient("draft", "check");
        var service = NewService(factory: fake);
        await service.RunPrimaryDraftAsync();
        await service.RunVerificationPassAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AskModelAsync(RedTeamSpeaker.ModelA, "   "));

        Assert.Equal(ResearchModeInfo.EmptyFollowUpRefusal, ex.Message);
        Assert.Equal(2, fake.CompleteCallCount);
    }

    [Fact]
    public async Task Notes_RedactUnlistedUrls()
    {
        var fake = new ScriptedClient(
            "See https://example.com/invented and keep https://juliuskeijzer.nl/een-zekering-geen-geweten/",
            "Verified.");
        var service = NewService(
            documentMarkdown: "Source: https://juliuskeijzer.nl/een-zekering-geen-geweten/",
            factory: fake);

        await service.RunPrimaryDraftAsync();
        await service.RunVerificationPassAsync();
        string notes = service.BuildNotesMarkdown();

        Assert.Contains("https://juliuskeijzer.nl/een-zekering-geen-geweten/", notes);
        Assert.Contains("Provenance check", notes);
        string body = notes.Split("## Provenance check")[0];
        Assert.DoesNotContain("https://example.com/invented", body);
        Assert.Contains("https://example.com/invented", notes.Split("## Provenance check")[1]);
    }

    [Fact]
    public async Task AskA_AfterStart_UsesTheTypedQuestion()
    {
        var fake = new ScriptedClient("draft", "check", "A revises the opening.");
        var service = NewService(factory: fake);
        await service.RunPrimaryDraftAsync();
        await service.RunVerificationPassAsync();
        service.AddUserTurn("Maak de opening korter.");

        var turn = await service.AskModelAsync(RedTeamSpeaker.ModelA, "Maak de opening korter.");

        Assert.Equal(3, fake.CompleteCallCount);
        Assert.Equal(RedTeamSpeaker.ModelA, turn.Speaker);
        Assert.Contains("Maak de opening korter.", fake.LastUserPrompt);
        Assert.Contains("Do not publish", fake.LastUserPrompt);
    }

    private static BlogPostService NewService(
        string documentMarkdown = "The workbench lamp goes on. Causes cascade.",
        string brief = "Write about staying humble after a model helps.",
        string? authorExamples = null,
        ScriptedClient? factory = null)
    {
        return new BlogPostService(
            new AppSettings(),
            "Workbench notes",
            documentMarkdown,
            brief,
            authorExamples,
            BlogVoice.DefaultProfile("nl"),
            "nl",
            guidanceContext: GlobalGuidanceDefaults.Moral,
            factory: factory?.Factory);
    }

    private sealed class ScriptedClient
    {
        private readonly Queue<string> _replies;
        public int CompleteCallCount { get; private set; }
        public string LastSystemPrompt { get; private set; } = string.Empty;
        public string LastUserPrompt { get; private set; } = string.Empty;

        public ScriptedClient(params string[] replies)
        {
            _replies = new Queue<string>(replies);
        }

        public BlogPostService.AiClientFactory Factory => (_, _) => new Client(this);

        private sealed class Client : IAiClient
        {
            private readonly ScriptedClient _owner;

            public Client(ScriptedClient owner) => _owner = owner;

            public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
            {
                _owner.CompleteCallCount++;
                _owner.LastSystemPrompt = systemPrompt;
                _owner.LastUserPrompt = userPrompt;
                string reply = _owner._replies.Count > 0 ? _owner._replies.Dequeue() : "ok";
                return Task.FromResult(reply);
            }

            public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<string>>(["fake"]);
        }
    }
}
