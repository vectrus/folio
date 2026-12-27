using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ai;

public class InnovationResearchTests
{
    [Fact]
    public void GapMapPrompt_IncludesGapSectionsSkillAndMoral()
    {
        FolioSkill skill = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.HistoryId)!;
        string moral = GlobalGuidanceDefaults.Moral;
        var service = NewService(
            ResearchMode.GapMap,
            skill,
            moral,
            constraintBrief: "Purpose: map what is still unasked. Better means fewer hidden gaps.");

        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("Known facts", prompt);
        Assert.Contains("Weak claims", prompt);
        Assert.Contains("Missing evidence", prompt);
        Assert.Contains("Unasked questions", prompt);
        Assert.Contains("Candidate gaps", prompt);
        Assert.Contains("Folio skill", prompt);
        Assert.Contains("Constraint brief", prompt);
        Assert.Contains("Whose interest does this serve?", prompt);
        Assert.True(FolioSkillGuard.PromptStillContainsMoral(prompt, moral));
    }

    [Fact]
    public async Task OpeningRound_DoesNotCallBeforeStart_ThenCallsAThenB()
    {
        var fake = new ScriptedClient("A gap map", "B verification");
        var service = NewService(ResearchMode.GapMap, factory: fake);

        Assert.Equal(0, fake.CompleteCallCount);
        Assert.False(service.OpeningRoundComplete);

        await service.RunPrimaryResearchAsync();
        Assert.Equal(1, fake.CompleteCallCount);
        Assert.False(service.OpeningRoundComplete);

        await service.RunVerificationPassAsync();
        Assert.Equal(2, fake.CompleteCallCount);
        Assert.True(service.OpeningRoundComplete);
    }

    [Fact]
    public void EmptyFollowUp_StartsNothing()
    {
        Assert.True(ResearchModeInfo.IsFollowUpEmpty(""));
        Assert.True(ResearchModeInfo.IsFollowUpEmpty("   "));
        Assert.False(ResearchModeInfo.IsFollowUpEmpty("Keep hypothesis 2."));
        Assert.Equal("Type a research question or instruction first.", ResearchModeInfo.EmptyFollowUpRefusal);
    }

    [Fact]
    public async Task GapMapNotes_MentionSkillMoralAndMode()
    {
        FolioSkill skill = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.EducationId)!;
        var fake = new ScriptedClient("known facts", "overclaim check");
        var service = NewService(
            ResearchMode.GapMap,
            skill,
            GlobalGuidanceDefaults.Moral,
            factory: fake);

        await service.RunPrimaryResearchAsync();
        await service.RunVerificationPassAsync();
        string notes = service.BuildNotesMarkdown();

        Assert.Contains("Folio skill", notes);
        Assert.Contains("Global moral: included", notes);
        Assert.Contains("Research mode: Gap map", notes);
    }

    [Fact]
    public void PriorArtAndContradiction_KeepMoralWhenGuidanceCheckboxIsOff()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-innov-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new LibraryStore(root);
            library.EnsureInitialized();
            var settings = new AppSettings { LibraryRootPath = root, MaxInputCharacters = 50_000 };
            var assist = SessionAssistContext.Build(
                settings,
                "Short document about a statute.",
                "statute",
                attachLibrary: false,
                projectId: null,
                itemIds: null,
                includeMemory: false,
                includeGuidance: false,
                webSearchEnabled: false,
                libraryStore: library);

            Assert.Contains("Whose interest does this serve?", assist.GuidanceMarkdown);

            var prior = NewService(
                ResearchMode.PriorArt,
                FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.LawPolicyId),
                assist.GuidanceMarkdown);
            var contradiction = NewService(
                ResearchMode.ContradictionHunt,
                FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.LawPolicyId),
                assist.GuidanceMarkdown);

            string priorPrompt = prior.BuildPrimaryUserPrompt();
            string contradictionPrompt = contradiction.BuildPrimaryUserPrompt();
            Assert.Contains("Whose interest does this serve?", priorPrompt);
            Assert.Contains("Whose interest does this serve?", contradictionPrompt);
            Assert.Contains("## Global moral", priorPrompt);
            Assert.DoesNotContain("You assist research and red-team work on Markdown sources.", priorPrompt);
            Assert.DoesNotContain("## Global rules", priorPrompt);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void PriorArtPrompt_ForbidsInventedUrls()
    {
        var service = NewService(
            ResearchMode.PriorArt,
            web: "## Web search\n\n- Title: Hit\n  URL: https://provided.example/hit\n");
        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("source that was actually present", prompt);
        Assert.Contains("https://provided.example/hit", prompt);
        Assert.Contains("Do not invent URLs", prompt);
    }

    [Fact]
    public async Task PriorArtNotes_RedactUrlsThatWereNotProvided()
    {
        var fake = new ScriptedClient(
            "Earlier work: https://provided.example/hit and https://invented.example/paper",
            "Keep https://provided.example/hit; drop invented links.");
        var service = NewService(
            ResearchMode.PriorArt,
            web: "URL: https://provided.example/hit",
            factory: fake);

        await service.RunPrimaryResearchAsync();
        await service.RunVerificationPassAsync();
        string notes = service.BuildNotesMarkdown();

        Assert.Contains("https://provided.example/hit", notes);
        Assert.DoesNotContain("https://invented.example/paper", notes.Split("## Provenance check")[0]);
        Assert.Contains("unlisted URL omitted", notes);
    }

    [Fact]
    public void ContradictionPrompt_KeepsBothSidesVisible()
    {
        var service = NewService(ResearchMode.ContradictionHunt);
        string prompt = service.BuildPrimaryUserPrompt();
        string verify = service.BuildVerificationUserPrompt("A listed a conflict.");
        Assert.Contains("both sides visible", prompt);
        Assert.Contains("wording difference", verify);
    }

    [Fact]
    public void TransferPrompt_EmptyMemory_StillRunsOnDocument()
    {
        var service = NewService(ResearchMode.Transfer, memoryWasEmpty: true);
        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("Geometric memory was empty", prompt);
        Assert.Contains("nearby, not proven", prompt);
        Assert.Contains("# Document:", prompt);
    }

    [Fact]
    public void TransferPrompt_FakeNeighbour_NamesProjectAndMarksLoose()
    {
        string memory =
            "### LFP pack notes (Research) · Beta\n" +
            "- Memory id: `beta/item`\n" +
            "- Similarity: 0.110  ·  map: (0.10, 0.20)\n";
        var service = NewService(ResearchMode.Transfer, memory: memory, memoryWasEmpty: false);
        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("LFP pack notes", prompt);
        Assert.Contains("Beta", prompt);
        Assert.Contains("nearby, not proven", prompt);
        Assert.Contains("loose", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GeometricMemoryQuery_EmptyAndFakeNeighbour()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-xfer-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            store.EnsureInitialized();
            var memory = GeometricMemoryStore.ForLibrary(store);
            var empty = memory.Query(store, "lithium iron phosphate", 4_000);
            Assert.Empty(empty.Hits);
            Assert.Contains("empty", empty.Summary, StringComparison.OrdinalIgnoreCase);

            var alpha = store.CreateProject("Alpha");
            var beta = store.CreateProject("Beta");
            store.AddMarkdownItem(
                alpha.Id,
                "Battery chemistry",
                "# Lithium iron phosphate\n\nLFP battery cells prefer thermal stability and long cycle life.",
                LibraryItemKind.Source);
            store.AddMarkdownItem(
                beta.Id,
                "LFP pack notes",
                "# Pack design\n\nLithium iron phosphate cells trade energy density for thermal stability.",
                LibraryItemKind.Research);

            var query = memory.Query(store, "Review lithium iron phosphate thermal stability", 8_000);
            Assert.NotEmpty(query.Hits);
            Assert.Contains(query.Hits, h => h.Node.ProjectName is "Alpha" or "Beta");
            Assert.Contains("Battery chemistry", query.Markdown + string.Join(" ", query.Hits.Select(h => h.Node.Title)));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void HypothesisPrompt_LabelsHypothesesAndKeepsMoral()
    {
        var service = NewService(
            ResearchMode.HypothesisSheet,
            FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.EconomicsId),
            GlobalGuidanceDefaults.Moral);
        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("Label every item as a hypothesis", prompt);
        Assert.Contains("cheapest next check", prompt);
        Assert.Contains("Do not declare a winner", prompt);
        Assert.Contains("Whose interest does this serve?", prompt);
        Assert.Contains("MORAL.md", prompt);
    }

    [Fact]
    public async Task HypothesisNotes_RequireBPass_AndKeepHypothesisLabelInstruction()
    {
        var fake = new ScriptedClient(
            "## Hypothesis 1\nHypothesis: incentive X moved the measured price.",
            "The weakest hypothesis is still a hypothesis.");
        var service = NewService(ResearchMode.HypothesisSheet, factory: fake);
        await service.RunPrimaryResearchAsync();
        Assert.False(service.OpeningRoundComplete);
        await service.RunVerificationPassAsync();
        Assert.True(service.OpeningRoundComplete);

        string notes = service.BuildNotesMarkdown();
        Assert.Contains("Hypothesis", notes);
        Assert.Contains("Research mode: Hypothesis sheet", notes);
    }

    [Fact]
    public void Synthesis_RefusesEmptyDocumentAndEmptyBrief()
    {
        Assert.Equal(
            "Synthesis needs a document or a human brief.",
            ResearchService.RefuseIfCannotStart(ResearchMode.Synthesis, "  ", ""));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new ResearchService(
                new AppSettings(),
                "Untitled",
                "",
                mode: ResearchMode.Synthesis,
                constraintBrief: ""));
        Assert.Contains("document or a human brief", ex.Message);

        var allowed = new ResearchService(
            new AppSettings(),
            "Untitled",
            "",
            guidanceContext: GlobalGuidanceDefaults.Moral,
            mode: ResearchMode.Synthesis,
            constraintBrief: "Draft a next-step proposal for the reading group.");
        Assert.Contains("Constraint brief", allowed.BuildPrimaryUserPrompt());
    }

    [Fact]
    public async Task SynthesisDraft_ContainsProvenanceOpenQuestions_AndRunsB()
    {
        var fake = new ScriptedClient(
            "## Problem\n...\n## Open questions\nWhat is still unknown?\n## Sources\nDocument.",
            "Restored uncertainty. Open questions remain.");
        var service = NewService(
            ResearchMode.Synthesis,
            attachedNotes: "## Gap map notes\nMissing evidence on sample size.",
            sourceItemIds: ["item-gap-1"],
            factory: fake);

        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("open questions", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("provenance", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("item-gap-1", prompt);

        await service.RunPrimaryResearchAsync();
        await service.RunVerificationPassAsync();
        Assert.Equal(2, fake.CompleteCallCount);

        string notes = service.BuildNotesMarkdown();
        Assert.Contains("Source item ids", notes);
        Assert.Contains("item-gap-1", notes);
        Assert.Contains("draft proposal", notes);
        Assert.Contains("Open questions", notes);
        Assert.Contains("Model B", notes);
    }

    [Fact]
    public void ExistingResearchPrompt_StillAsksForFactsAndOpenDiscussion()
    {
        var service = NewService(ResearchMode.Research, FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.PhilosophyId));
        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("Established facts", prompt);
        Assert.Contains("Open discussion questions", prompt);
        Assert.Contains("Folio skill", prompt);
    }

    [Fact]
    public void ResearchPrompt_IncludesSessionSourcesAndFurtherReading()
    {
        var service = new ResearchService(
            new AppSettings(),
            "Untitled",
            "A planning conversation that refers to a book.",
            guidanceContext: GlobalGuidanceDefaults.Moral,
            skill: FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.PhilosophyId),
            sessionSourcesContext: "### Process and Reality\n\nWhitehead writes that reality is process.",
            furtherReadingContext: "- [Notes](https://example.com/notes)");

        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("## Session sources", prompt);
        Assert.Contains("Whitehead writes that reality is process.", prompt);
        Assert.Contains("## Further reading", prompt);
        Assert.Contains("https://example.com/notes", prompt);
        Assert.Contains("Do not say it is missing when its contents were provided", prompt);
    }

    [Fact]
    public void RestorePriorNotes_AllowsContinueWithoutANewOpeningRound()
    {
        var service = NewService(ResearchMode.Research);
        Assert.False(service.OpeningRoundComplete);
        service.RestorePriorNotes("# Research notes\n\nPrior findings.");
        Assert.True(service.OpeningRoundComplete);
        Assert.Contains("Prior findings.", service.Turns[0].Text);
    }

    [Fact]
    public async Task HumanEditedResults_ReplaceNotesAndFollowUpPrompt()
    {
        var fake = new ScriptedClient("Opening A notes", "Opening B notes", "Follow-up A");
        var service = NewService(ResearchMode.Research, factory: fake);

        await service.RunPrimaryResearchAsync();
        await service.RunVerificationPassAsync();
        Assert.Equal("Opening A notes", service.WorkingResultText(RedTeamSpeaker.ModelA));
        Assert.Equal("Opening B notes", service.WorkingResultText(RedTeamSpeaker.ModelB));

        service.ApplyHumanResultEdits("Edited A finding about Tegen technocratie.", "Edited B check.");
        string notes = service.BuildNotesMarkdown();
        Assert.Contains("Edited A finding about Tegen technocratie.", notes);
        Assert.Contains("Edited B check.", notes);
        Assert.DoesNotContain("Opening A notes", notes);
        Assert.DoesNotContain("Opening B notes", notes);

        service.AddUserTurn("Use the edited finding.");
        await service.AskModelAsync(RedTeamSpeaker.ModelA, "Use the edited finding.");
        Assert.Contains("Edited A finding about Tegen technocratie.", fake.LastUserPrompt);
        Assert.Contains("Edited B check.", fake.LastUserPrompt);
        Assert.Contains("Edited A finding about Tegen technocratie.", service.WorkingResultText(RedTeamSpeaker.ModelA));
        Assert.Contains("Follow-up A", service.WorkingResultText(RedTeamSpeaker.ModelA));
        Assert.Contains("Follow-up A", service.BuildNotesMarkdown());
    }

    private static ResearchService NewService(
        ResearchMode mode,
        FolioSkill? skill = null,
        string? moral = null,
        string? constraintBrief = null,
        string? attachedNotes = null,
        string? memory = null,
        string? web = null,
        bool memoryWasEmpty = false,
        IReadOnlyList<string>? sourceItemIds = null,
        ScriptedClient? factory = null)
    {
        return new ResearchService(
            new AppSettings(),
            "Sample document",
            "A short capable markdown document about the subject under study.",
            webSearchContext: web,
            memoryContext: memory,
            guidanceContext: moral ?? GlobalGuidanceDefaults.Moral,
            skill: skill ?? FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId),
            mode: mode,
            constraintBrief: constraintBrief,
            attachedNotes: attachedNotes,
            memoryWasEmpty: memoryWasEmpty,
            sourceItemIds: sourceItemIds,
            factory: factory?.Factory);
    }

    private static void TryDelete(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class ScriptedClient
    {
        private readonly Queue<string> _replies;
        public int CompleteCallCount { get; private set; }
        public string LastUserPrompt { get; private set; } = string.Empty;

        public ScriptedClient(params string[] replies)
        {
            _replies = new Queue<string>(replies);
        }

        public ResearchService.AiClientFactory Factory => (_, _) => new Client(this);

        private sealed class Client : IAiClient
        {
            private readonly ScriptedClient _owner;

            public Client(ScriptedClient owner) => _owner = owner;

            public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
            {
                _owner.CompleteCallCount++;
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
