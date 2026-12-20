using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class SelectionAssistServiceTests
{
    private sealed class FakeClient(string reply, List<(string System, string User)> calls) : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            calls.Add((systemPrompt, userPrompt));
            return Task.FromResult(reply);
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }

    private const string Doc = "Intro line.\n\nThe quick brown fox jumps.\n\nOutro line.";

    private static (SelectionAssistService Service, List<(string System, string User)> Calls, List<(AiProvider, string)> Created)
        Make(string reply, AppSettings? settings = null)
    {
        settings ??= new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelAId = "model-a",
            ModelBProvider = AiProvider.OpenAi,
            ModelBId = "model-b",
        };
        var calls = new List<(string, string)>();
        var created = new List<(AiProvider, string)>();
        int start = Doc.IndexOf("The quick", StringComparison.Ordinal);
        int length = "The quick brown fox jumps.".Length;
        var service = new SelectionAssistService(
            settings,
            "Doc",
            Doc,
            start,
            length,
            "MORAL: be kind.",
            (provider, id) =>
            {
                created.Add((provider, id));
                return new FakeClient(reply, calls);
            });
        return (service, calls, created);
    }

    [Fact]
    public void Constructor_RefusesEmptySelection()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new SelectionAssistService(new AppSettings(), "Doc", Doc, 0, 0));
        Assert.Throws<InvalidOperationException>(() =>
            new SelectionAssistService(new AppSettings(), "Doc", "   \n  ", 0, 3));
    }

    [Fact]
    public async Task Rewrite_UsesChosenModel_AndSendsSelectionAndContext()
    {
        var (service, calls, created) = Make("Fast foxes leap.");

        string draftB = await service.RewriteAsync(RedTeamSpeaker.ModelB, "make it shorter");
        Assert.Equal("Fast foxes leap.", draftB);
        Assert.Equal((AiProvider.OpenAi, "model-b"), created[0]);

        await service.RewriteAsync(RedTeamSpeaker.ModelA, "make it shorter");
        Assert.Equal((AiProvider.Anthropic, "model-a"), created[1]);

        string user = calls[0].User;
        Assert.Contains("make it shorter", user);
        Assert.Contains("The quick brown fox jumps.", user);
        Assert.Contains("Intro line.", user);
        Assert.Contains("Outro line.", user);
        Assert.Contains("MORAL: be kind.", user);
    }

    [Fact]
    public async Task Rewrite_RequiresInstruction()
    {
        var (service, _, _) = Make("x");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RewriteAsync(RedTeamSpeaker.ModelA, "   "));
    }

    [Fact]
    public async Task Rewrite_IncludesResearchRedTeamAndPreviousDraftWhenGiven()
    {
        var (service, calls, _) = Make("ok");
        await service.RewriteAsync(
            RedTeamSpeaker.ModelA,
            "tighten",
            researchNotes: "RESEARCH-X",
            redTeamNotes: "CRITIQUE-Y",
            previousDraft: "DRAFT-Z",
            webSearchMarkdown: "WEB-W");

        string user = calls[0].User;
        Assert.Contains("RESEARCH-X", user);
        Assert.Contains("CRITIQUE-Y", user);
        Assert.Contains("DRAFT-Z", user);
        Assert.Contains("WEB-W", user);
    }

    [Fact]
    public void CleanRewrite_StripsFencesAndPreamble()
    {
        Assert.Equal("Hello.", SelectionAssistService.CleanRewrite("```markdown\nHello.\n```"));
        Assert.Equal("Hello.", SelectionAssistService.CleanRewrite("Here is the rewrite:\nHello."));
        Assert.Equal("Plain text.", SelectionAssistService.CleanRewrite("  Plain text.  "));
        Assert.Equal("Keep: this line", SelectionAssistService.CleanRewrite("Keep: this line"));
    }

    [Fact]
    public void PreserveEdgeWhitespace_KeepsOriginalEdges()
    {
        Assert.Equal("\n\nNew text.\n", SelectionAssistService.PreserveEdgeWhitespace("\n\nOld.\n", "  New text. "));
        Assert.Equal("New", SelectionAssistService.PreserveEdgeWhitespace("Old", "New"));
    }

    [Fact]
    public async Task Rewrite_PreservesTrailingNewlineOfSelection()
    {
        var settings = new AppSettings();
        string doc = "A\n\nParagraph one.\n\nB";
        int start = doc.IndexOf("Paragraph", StringComparison.Ordinal);
        var service = new SelectionAssistService(
            settings, "Doc", doc, start, "Paragraph one.\n".Length, null,
            (_, _) => new FakeClient("Paragraph uno.", new List<(string, string)>()));

        string draft = await service.RewriteAsync(RedTeamSpeaker.ModelA, "translate");
        Assert.Equal("Paragraph uno.\n", draft);
    }

    [Fact]
    public async Task Research_RedactsUrlsThatWereNotProvided()
    {
        var (service, _, _) = Make("See https://made-up.example/x and https://real.example/a for more.");
        string notes = await service.ResearchAsync(
            RedTeamSpeaker.ModelA, "check", "1. **T**\n   - URL: https://real.example/a");

        Assert.Contains("https://real.example/a", notes);
        Assert.DoesNotContain("https://made-up.example/x", notes);
    }

    [Fact]
    public async Task RedTeam_ReviewsDraftWhenDifferentFromOriginal()
    {
        var (service, calls, _) = Make("critique");
        await service.RedTeamAsync(RedTeamSpeaker.ModelB, "A NEW DRAFT", "focus on tone");

        string user = calls[0].User;
        Assert.Contains("A NEW DRAFT", user);
        Assert.Contains("proposed rewrite", user);
        Assert.Contains("focus on tone", user);
        Assert.Contains("The quick brown fox jumps.", user);
    }

    [Fact]
    public async Task RedTeam_ReviewsOriginalWhenNoDraft()
    {
        var (service, calls, _) = Make("critique");
        await service.RedTeamAsync(RedTeamSpeaker.ModelA, null, null);

        Assert.Contains("the selected passage", calls[0].User);
        Assert.DoesNotContain("proposed rewrite", calls[0].User);
    }

    [Fact]
    public void SuggestQueries_UsesInstructionAndSentences()
    {
        var queries = SelectionAssistService.SuggestQueries(
            "The Eiffel Tower was completed in 1889. It is 330 metres tall and made of wrought iron.",
            "check the dates");

        Assert.Equal("check the dates", queries[0]);
        Assert.Contains(queries, q => q.Contains("Eiffel Tower", StringComparison.Ordinal));
        Assert.True(queries.Count <= 3);
    }
}
