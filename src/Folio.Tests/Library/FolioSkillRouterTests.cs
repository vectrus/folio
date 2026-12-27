using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Library;

public class FolioSkillRouterTests
{
    [Fact]
    public void Match_ReusesPhilosophySkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Kant and the categorical imperative",
            "This philosophy essay asks whether a maxim can be willed as a universal law. Ethics and Kant are the subject.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.PhilosophyId, result.MatchedSkill?.Id);
        Assert.False(result.NeedsGeneration);
    }

    [Fact]
    public void Match_ReusesNeuroscienceSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Synaptic plasticity in the hippocampus",
            "Neuroscience notes on hippocampal synapses, cortex, and fMRI method limits.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.NeuroscienceId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesMarketingResearchSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Marketing research on brand loyalty",
            "This campaign study uses a consumer survey, segmentation, and brand positioning notes.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.MarketingResearchId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesProgrammingTechnologySkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Debugging a Python API",
            "Programming notes on a software codebase, compiler errors, and API runtime behaviour.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.ProgrammingTechnologyId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesPhysicsSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Entropy in thermodynamics",
            "Physics notes on quantum measurements, photons, and Maxwell equations.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.PhysicsId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesHistorySkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Source criticism of a medieval chronicle",
            "History notes on historiography, archives, dating, and primary-source bias of the record.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.HistoryId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesLawPolicySkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Jurisdiction of a public-policy statute",
            "Law and policy notes on legislation, regulation, treaty text, and case-law interpretation.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.LawPolicyId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesEconomicsSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Incentives and inflation",
            "Economics notes on GDP, elasticity, monetary policy, and what a fiscal number counts.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.EconomicsId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesDesignHciSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Usability of a clinic kiosk",
            "Design and HCI notes on accessibility, interaction-design, user-research, and WCAG checks.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.DesignHciId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesEducationSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Classroom evidence for a curriculum",
            "Education notes on pedagogy, formative-assessment, and a learning-outcome claim.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.EducationId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesEarthClimateSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Sea-level scenarios",
            "Earth and climate notes on greenhouse measurements, paleoclimate records, and IPCC scenarios.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.EarthClimateId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_ReusesMathematicsSkill()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "A topology theorem",
            "Mathematics notes on a lemma, axiom, proof-sketch, and a counterexample.");

        Assert.True(result.StrongMatch);
        Assert.Equal(FolioSkillDefaults.MathematicsId, result.MatchedSkill?.Id);
    }

    [Fact]
    public void Match_UnknownSubject_NeedsGeneration()
    {
        var skills = FolioSkillDefaults.AllSeeds;
        var result = FolioSkillRouter.Match(
            skills,
            "Warehouse picking routes",
            "Quarterly logistics dashboard for warehouse picking routes and pallet slots.");

        Assert.False(result.StrongMatch);
        Assert.True(result.NeedsGeneration);
        Assert.Equal(FolioSkillDefaults.GeneralFactsId, result.FallbackSkill.Id);
    }

    [Fact]
    public void Match_ReusesGeneratedSkillForNearbySubject()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-skill-router-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FolioSkillStore(root);
            store.EnsureDefaults();
            store.Save(
                """
                ---
                id: warehouse-logistics
                title: Warehouse logistics
                subjects: warehouse, logistics, picking, pallet
                origin: generated
                ---

                # Warehouse logistics

                ## When to use
                Warehouse operations.

                ## Evidence standard
                Counts and routes from the document.

                ## Method
                Trace the route.

                ## Open discussion
                Which constraint is still open?

                ## Prompt
                Research warehouse facts.

                ## Red-team angle
                Challenge throughput claims.
                """);

            var result = FolioSkillRouter.Match(
                store.List(),
                "Pallet slots in the warehouse",
                "Logistics notes on warehouse picking routes.");

            Assert.True(result.StrongMatch);
            Assert.Equal("warehouse-logistics", result.MatchedSkill?.Id);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EnsureSkill_DoesNotGenerate_WhenStoredSkillFits()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-skill-gen-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fake = new CountingClient();
            var settings = new AppSettings { LibraryRootPath = root };
            var service = new FolioSkillService(settings, new FolioSkillStore(root), (_, _) => fake);

            FolioSkill skill = await service.EnsureSkillAsync(
                "Aristotle and virtue ethics",
                "A philosophy chapter on Aristotle, ethics, and the good life.");

            Assert.Equal(FolioSkillDefaults.PhilosophyId, skill.Id);
            Assert.Equal(0, fake.CompleteCallCount);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EnsureSkill_GeneratesOnlyWhenNothingFits_AndKeepsMoralInPrompt()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-skill-gen-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fake = new CountingClient();
            var settings = new AppSettings { LibraryRootPath = root };
            var store = new FolioSkillStore(root);
            new GlobalGuidanceStore(root).EnsureDefaults();
            var service = new FolioSkillService(settings, store, (_, _) => fake);

            FolioSkill skill = await service.EnsureSkillAsync(
                "Warehouse picking routes",
                "Quarterly logistics dashboard for warehouse picking routes and pallet slots.");

            Assert.Equal(1, fake.CompleteCallCount);
            Assert.Equal(FolioSkillOrigin.Generated, skill.Origin);
            Assert.Contains("Whose interest does this serve?", fake.LastUserPrompt);
            Assert.Contains("MORAL.md", fake.LastUserPrompt);
            Assert.True(File.Exists(store.PathFor(skill.Id)));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ResearchPrompt_IncludesSkillFactsOpenDiscussionAndMoral()
    {
        FolioSkill skill = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.PhilosophyId)!;
        string moral = new GlobalGuidanceStore(Path.Combine(Path.GetTempPath(), "Folio-moral-" + Guid.NewGuid().ToString("N")))
            .LoadMoralPromptMarkdown();
        var service = new ResearchService(
            new AppSettings(),
            "Kant",
            "Ethics essay.",
            guidanceContext: moral,
            skill: skill);

        string prompt = service.BuildPrimaryUserPrompt();
        Assert.Contains("Folio skill", prompt);
        Assert.Contains("Open discussion", prompt);
        Assert.Contains("Competing interpretations", prompt);
        Assert.Contains("Whose interest does this serve?", prompt);
        Assert.True(FolioSkillGuard.PromptStillContainsMoral(prompt, moral));
    }

    [Fact]
    public void RedTeamPrompt_UsesSkillAngle_AndKeepsMoral()
    {
        FolioSkill skill = FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.NeuroscienceId)!;
        string moral = GlobalGuidanceDefaults.Moral;
        var service = new RedTeamService(
            new AppSettings(),
            "Hippocampus",
            "Notes on synapses.",
            guidanceContext: moral,
            skill: skill);

        string prompt = service.BuildOpeningUserPromptA();
        Assert.Contains(skill.RedTeamAngle.Split('\n')[0].Trim(), prompt);
        Assert.Contains("Whose interest does this serve?", prompt);
    }

    private sealed class CountingClient : IAiClient
    {
        public int CompleteCallCount { get; private set; }
        public string LastUserPrompt { get; private set; } = string.Empty;

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            CompleteCallCount++;
            LastUserPrompt = userPrompt;
            return Task.FromResult(
                """
                ---
                id: warehouse-logistics
                title: Warehouse logistics
                subjects: warehouse, logistics, picking
                origin: generated
                ---

                # Warehouse logistics

                ## When to use
                Warehouse texts.

                ## Evidence standard
                Counts from the document.

                ## Method
                Trace the route.

                ## Open discussion
                Which constraint remains open?

                ## Prompt
                Stay factual.

                ## Red-team angle
                Challenge throughput claims.
                """);
        }

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["fake"]);
    }
}
