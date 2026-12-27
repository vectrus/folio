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
        Assert.False(service.HasDraft);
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
    public async Task Draft_NeedsOneModel_AndNoCheckRunsByItself()
    {
        var fake = new ScriptedClient("```markdown\n# Werkbank\n\nIk denk dat de werkbank een betere analogie is.\n```");
        var service = NewService(factory: fake, pair: One);

        string draft = await service.RunPrimaryDraftAsync();

        Assert.Equal(1, fake.CompleteCallCount);
        Assert.False(service.HasSecondModel);
        Assert.StartsWith("# Werkbank", draft);
        Assert.DoesNotContain("```", draft);
        string notes = service.BuildNotesMarkdown();
        Assert.Contains("# Blog draft:", notes);
        Assert.Contains("unpublished draft", notes);
        Assert.Contains("Global moral: included", notes);
        Assert.Contains("Author examples: not supplied", notes);
        Assert.Contains("Ik denk dat de werkbank", notes);
        Assert.DoesNotContain("Model B", notes);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.DiscussAsync(RedTeamSpeaker.ModelB, "Hi"));
    }

    [Fact]
    public async Task EmptyFollowUp_StartsNothing()
    {
        var fake = new ScriptedClient("draft");
        var service = NewService(factory: fake);
        await service.RunPrimaryDraftAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.DiscussAsync(RedTeamSpeaker.ModelA, "   "));

        Assert.Equal(ResearchModeInfo.EmptyFollowUpRefusal, ex.Message);
        Assert.Equal(1, fake.CompleteCallCount);
    }

    [Fact]
    public async Task ModelText_LosesUnlistedUrls_AndTheNotesNameThem()
    {
        var fake = new ScriptedClient(
            "See https://example.com/invented and keep https://juliuskeijzer.nl/een-zekering-geen-geweten/",
            "<change><old>See</old><new>Look at https://example.com/second</new></change>");
        var service = NewService(
            documentMarkdown: "Source: https://juliuskeijzer.nl/een-zekering-geen-geweten/",
            factory: fake);

        await service.RunPrimaryDraftAsync();
        BlogReply reply = await service.DiscussAsync(RedTeamSpeaker.ModelA, "Other opening");
        Assert.DoesNotContain("example.com", Assert.Single(reply.Changes).New);
        string[] notes = service.BuildNotesMarkdown().Split("## Provenance check");

        Assert.Contains("https://juliuskeijzer.nl/een-zekering-geen-geweten/", notes[0]);
        Assert.DoesNotContain("https://example.com/invented", notes[0]);
        Assert.Contains("https://example.com/invented", notes[1]);
        Assert.Contains("https://example.com/second", notes[1]);
    }

    [Fact]
    public async Task Discuss_ReadsTheEditedText_AndOnlyProposes()
    {
        var fake = new ScriptedClient(
            "# Lamp\n\nThe lamp goes on.",
            "It opens slowly.\n<change>\n<why>shorter</why>\n<old>I wrote this myself.</old>\n<new>Mine.</new>\n</change>\nThat is all.",
            "Fine now.");
        var service = NewService(factory: fake);
        await service.RunPrimaryDraftAsync();
        service.SetDraft("# Lamp\n\nI wrote this myself.");

        BlogReply reply = await service.DiscussAsync(RedTeamSpeaker.ModelA, "Make it shorter.", "I wrote this");

        Assert.Contains("I wrote this myself.", fake.LastUserPrompt);
        Assert.DoesNotContain("The lamp goes on.\n\n## Discussion", fake.LastUserPrompt);
        Assert.Contains("Passage that the author selected", fake.LastUserPrompt);
        Assert.Contains("Do not publish", fake.LastUserPrompt);
        Assert.Contains("Whose interest does this serve?", fake.LastUserPrompt);
        BlogChange change = Assert.Single(reply.Changes);
        Assert.Equal(("I wrote this myself.", "Mine.", "shorter"), (change.Old, change.New, change.Why));
        Assert.Equal("It opens slowly.\n[Change 1]\nThat is all.", reply.Turn.Text);
        Assert.Equal("# Lamp\n\nI wrote this myself.", service.Draft);

        change.State = BlogChangeState.Rejected;
        await service.DiscussAsync(RedTeamSpeaker.ModelA, "And now?");
        Assert.Contains("Rejected: \"Mine.\"", fake.LastUserPrompt);
    }

    [Fact]
    public async Task Check_VerifiesBothQuotes_AndCanRunAgainOnTheNewText()
    {
        var fake = new ScriptedClient(
            "The lamp uses 5 watts. The lamp is red.",
            """
            <finding><passage>The lamp uses 5 watts.</passage><problem>The source says 7.</problem><basis>S1</basis><basis_quote>uses 7 watts</basis_quote><suggestion>The lamp uses 7 watts.</suggestion></finding>
            <finding><passage>The lamp is red.</passage><problem>Not in a source.</problem><basis>none</basis><basis_quote></basis_quote></finding>
            <finding><passage>The lamp is blue.</passage><problem>Made up.</problem><basis>S1</basis><basis_quote>a blue lamp</basis_quote></finding>
            <finding><passage>The lamp is red.</passage><problem>Made up.</problem><basis>S9</basis><basis_quote>x</basis_quote></finding>
            """,
            "<no_findings/>");
        var service = NewService(factory: fake, pair: One);
        await service.RunPrimaryDraftAsync();
        BlogCheckBasis basis = BlogCheckBases.Facts("Lamp data", "This lamp uses\n7 watts.", []);

        BlogCheckReport report = await service.RunCheckAsync(BlogCheckKind.Facts, basis);

        Assert.Equal(BlogCheckStatus.Findings, report.Status);
        Assert.Equal(["Lamp data"], report.ComparedWith);
        Assert.Collection(
            report.Findings,
            f => Assert.Equal((true, "Lamp data", "", "The lamp uses 7 watts."), (f.PassageFound, f.BasisTitle, f.BasisWarning, f.Suggestion)),
            f => Assert.Equal((true, ""), (f.PassageFound, f.BasisWarning)),
            f =>
            {
                Assert.False(f.PassageFound);
                Assert.Contains("cannot find this quote", f.BasisWarning);
            },
            f => Assert.Contains("did not name a text", f.BasisWarning));
        Assert.Equal("The lamp uses 5 watts. The lamp is red.", service.Draft);

        service.SetDraft("The lamp uses 7 watts.");
        report = await service.RunCheckAsync(BlogCheckKind.Facts, basis);
        Assert.Equal(BlogCheckStatus.NoFindings, report.Status);
        Assert.Contains("The lamp uses 7 watts.", fake.LastUserPrompt);
        Assert.DoesNotContain("5 watts", fake.LastUserPrompt);
    }

    [Fact]
    public async Task Check_WithoutMaterial_SaysSo_AndAsksNoModel()
    {
        var fake = new ScriptedClient("Draft text.");
        var service = NewService(factory: fake);
        await service.RunPrimaryDraftAsync();

        foreach (var (kind, basis) in new[]
                 {
                     (BlogCheckKind.Facts, BlogCheckBases.Facts("Empty", " ", [new SessionSource("Link", SessionSourceKind.Url, "", "https://example.com")])),
                     (BlogCheckKind.Style, BlogCheckBases.Style(" ", [])),
                     (BlogCheckKind.Moral, BlogCheckBases.Moral("\n")),
                 })
        {
            BlogCheckReport report = await service.RunCheckAsync(kind, basis);
            Assert.Equal(BlogCheckStatus.NothingToCompare, report.Status);
            Assert.False(string.IsNullOrWhiteSpace(report.Message));
        }

        Assert.Equal(1, fake.CompleteCallCount);
    }

    [Fact]
    public async Task Check_InAnotherForm_IsNoResult_InsteadOfAPass()
    {
        var service = NewService(factory: new ScriptedClient("Draft text.", "Looks great to me!"));
        await service.RunPrimaryDraftAsync();
        BlogCheckReport report = await service.RunCheckAsync(BlogCheckKind.Moral, BlogCheckBases.Moral("Do no harm."));
        Assert.Equal(BlogCheckStatus.Unreadable, report.Status);
        Assert.Contains("Looks great to me!", report.Message);
    }

    [Fact]
    public async Task FactsCheck_NamesAnAddressThatNoSourceHas_AlsoWhenThePersonTypedIt()
    {
        var service = NewService(factory: new ScriptedClient("Draft text.", "<no_findings/>"));
        await service.RunPrimaryDraftAsync();
        service.SetDraft("Draft text, see https://typed.example/page.");
        BlogCheckReport report = await service.RunCheckAsync(BlogCheckKind.Facts, BlogCheckBases.Facts("Doc", "Some source.", []));
        Assert.Equal("https://typed.example/page", Assert.Single(report.Findings).Passage);
    }

    [Fact]
    public async Task LocalOnlyMaterial_MarksEveryPromptWithTheArticle()
    {
        var fake = new ScriptedClient("Draft text.", "<no_findings/>", "ok");
        var service = NewService(documentMarkdown: LocalOnlyText.Label("Secret plan."), factory: fake);
        await service.RunPrimaryDraftAsync();
        await service.RunCheckAsync(BlogCheckKind.Style, BlogCheckBases.Style("Plain words.", []));
        Assert.Contains(LocalOnlyText.Marker, fake.LastUserPrompt);

        var own = NewService(documentMarkdown: LocalOnlyText.Label("Secret plan."), factory: fake);
        own.StartFromDocument();
        Assert.Equal("Secret plan.", own.Draft);
        Assert.Contains(LocalOnlyText.Marker, own.BuildDiscussUserPrompt("Shorter", null));
    }

    [Theory]
    [InlineData("It\u2019s a \u201Cgood\u201D\r\nlamp.", "It's a \"good\" lamp.", PassageMatch.Once)]
    [InlineData("One lamp. One lamp.", "One lamp.", PassageMatch.Several)]
    [InlineData("One lamp.", "Two lamps.", PassageMatch.Missing)]
    [InlineData("One lamp.", " ", PassageMatch.Missing)]
    [InlineData("a (b) [c] *d*", "(b) [c]", PassageMatch.Once)]
    public void PassageFinder_ForgivesSpacingAndQuotes_NotWords(string text, string passage, PassageMatch expected)
    {
        Assert.Equal(expected, PassageFinder.Find(text, passage, out _, out _));
    }

    private static readonly ModelPair One = new(ModelSlot.A, ModelSlot.A);

    private static BlogPostService NewService(
        string documentMarkdown = "The workbench lamp goes on. Causes cascade.",
        string brief = "Write about staying humble after a model helps.",
        string? authorExamples = null,
        ScriptedClient? factory = null,
        ModelPair? pair = null)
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
            factory: factory?.Factory,
            pair: pair);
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
