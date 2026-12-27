using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ai;

public class DiscussServiceTests
{
    [Fact]
    public void OpeningSession_DoesNotCallAModel()
    {
        var fake = new ScriptedClient("unused");
        var service = NewService(factory: fake);

        Assert.Equal(0, fake.CompleteCallCount);
        Assert.Empty(service.Turns);
    }

    [Fact]
    public void EmptyQuestion_StartsNothing()
    {
        Assert.True(DiscussService.IsQuestionEmpty(""));
        Assert.True(DiscussService.IsQuestionEmpty("   "));
        Assert.False(DiscussService.IsQuestionEmpty("How do I implement typed edges?"));
        Assert.Equal("Type a research question or instruction first.", ResearchModeInfo.EmptyFollowUpRefusal);
    }

    [Fact]
    public async Task AskA_CallsOnlyModelA()
    {
        var fake = new ScriptedClient("A answers the quoted passage.");
        var service = NewService(factory: fake);
        service.AddUserTurn("How do I implement typed edges?");

        var turn = await service.AskModelAsync(RedTeamSpeaker.ModelA, "How do I implement typed edges?");

        Assert.Equal(1, fake.CompleteCallCount);
        Assert.Equal(RedTeamSpeaker.ModelA, turn.Speaker);
        Assert.Contains("A answers", turn.Text);
        Assert.Contains("typed edges", fake.LastUserPrompt);
        Assert.Contains("## Document", fake.LastUserPrompt);
        Assert.Contains("Whose interest does this serve?", fake.LastUserPrompt);
        Assert.Contains("MORAL.md", fake.LastSystemPrompt);
    }

    [Fact]
    public async Task AskB_CallsOnlyModelB()
    {
        var fake = new ScriptedClient("B answers.");
        var service = NewService(factory: fake);

        var turn = await service.AskModelAsync(RedTeamSpeaker.ModelB, "What is still unknown?");

        Assert.Equal(1, fake.CompleteCallCount);
        Assert.Equal(RedTeamSpeaker.ModelB, turn.Speaker);
    }

    [Fact]
    public void Prompt_IncludesQuotedPassageAndSkill()
    {
        FolioSkill skill = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.ProgrammingTechnologyId)!;
        var service = NewService(
            skill: skill,
            quotedPassage: "explicit typed edges (is-a / example-of)");

        string prompt = service.BuildAskUserPrompt("How do I implement this?");

        Assert.Contains("## Quoted passage", prompt);
        Assert.Contains("explicit typed edges (is-a / example-of)", prompt);
        Assert.Contains("Answer that part first", prompt);
        Assert.Contains("Folio skill", prompt);
        Assert.Contains("How do I implement this?", prompt);
        Assert.Contains("implementation path", prompt);
    }

    [Fact]
    public async Task UpdatedDocument_IsUsedOnTheNextTurn()
    {
        var fake = new ScriptedClient("first", "second");
        var service = NewService(factory: fake);

        await service.AskModelAsync(RedTeamSpeaker.ModelA, "What does the note say?");
        service.UpdateDocument("Edited notes", "The human added typed edges and metadata facets.");
        await service.AskModelAsync(RedTeamSpeaker.ModelA, "Did the edit change the plan?");

        Assert.Equal(2, fake.CompleteCallCount);
        Assert.Contains("The human added typed edges and metadata facets.", fake.LastUserPrompt);
        Assert.Contains("Edited notes", fake.LastUserPrompt);
    }

    [Fact]
    public async Task EmptyDocument_RefusesWithoutCallingAModel()
    {
        var fake = new ScriptedClient("unused");
        var service = NewService(documentMarkdown: "   ", factory: fake);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AskModelAsync(RedTeamSpeaker.ModelA, "Hello?"));

        Assert.Equal(DiscussService.EmptyDocumentRefusal, ex.Message);
        Assert.Equal(0, fake.CompleteCallCount);
    }

    [Fact]
    public async Task Notes_MentionModelsMoralAndQuotedPassage()
    {
        var fake = new ScriptedClient("Use typed edges in the store.");
        var service = NewService(
            quotedPassage: "metadata facets",
            factory: fake);
        service.AddUserTurn("How should facets work?");
        await service.AskModelAsync(RedTeamSpeaker.ModelA, "How should facets work?");

        string notes = service.BuildNotesMarkdown();
        Assert.Contains("Discussion notes", notes);
        Assert.Contains("Research mode: Discussion", notes);
        Assert.Contains("Global moral: included", notes);
        Assert.Contains("metadata facets", notes);
        Assert.Contains("Use typed edges in the store.", notes);
        Assert.Contains("Model A", notes);
    }

    private static DiscussService NewService(
        string documentMarkdown = "A research note says a flat vector store can add typed edges.",
        string? quotedPassage = null,
        FolioSkill? skill = null,
        ScriptedClient? factory = null)
    {
        return new DiscussService(
            new AppSettings(),
            "Research notes",
            documentMarkdown,
            quotedPassage,
            guidanceContext: GlobalGuidanceDefaults.Moral,
            skill: skill ?? FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId),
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

        public DiscussService.AiClientFactory Factory => (_, _) => new Client(this);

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
