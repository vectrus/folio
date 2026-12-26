using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.Tests.Ai;

public class ModelSlotsTests
{
    [Fact]
    public void DefaultSettings_KeepModelCOff_AndPairAB()
    {
        var settings = new AppSettings();

        Assert.False(settings.ModelCEnabled);
        Assert.Equal(new[] { ModelSlot.A, ModelSlot.B }, settings.ConfiguredSlots());
        Assert.Equal(ModelPair.Default, settings.ResearchPair());
        Assert.Equal(ModelPair.Default, settings.RedTeamPair());
        Assert.False(settings.IsSlotConfigured(ModelSlot.C));
        Assert.Equal(ModelSlot.A, settings.NormalizeSlot(ModelSlot.C));
    }

    [Fact]
    public void ClampPair_WhenCDisabled_DropsCAndKeepsDistinctSlots()
    {
        var settings = new AppSettings { ModelCEnabled = false };

        ModelPair pair = settings.ClampPair(ModelSlot.C, ModelSlot.C);

        Assert.Equal(ModelSlot.A, pair.Primary);
        Assert.NotEqual(pair.Primary, pair.Partner);
        Assert.Contains(pair.Partner, settings.ConfiguredSlots());
    }

    [Fact]
    public void EnabledC_AppearsAsThirdConfiguredSlot()
    {
        var settings = new AppSettings
        {
            ModelCEnabled = true,
            ModelCProvider = AiProvider.OpenAi,
            ModelCId = "gpt-4.1",
        };

        Assert.Equal(new[] { ModelSlot.A, ModelSlot.B, ModelSlot.C }, settings.ConfiguredSlots());
        Assert.Equal(AiProvider.OpenAi, settings.ProviderOf(ModelSlot.C));
        Assert.Equal("gpt-4.1", settings.ModelIdOf(ModelSlot.C));
        Assert.Contains("C /", settings.DisplayOf(ModelSlot.C));
        Assert.Contains("gpt-4.1", settings.RoleDisplay(ModelSlot.C));
    }

    [Fact]
    public async Task ResearchService_UsesSelectedPairSlots()
    {
        var settings = new AppSettings
        {
            ModelAProvider = AiProvider.Anthropic,
            ModelAId = "model-a",
            ModelBProvider = AiProvider.OpenAi,
            ModelBId = "model-b",
            ModelCEnabled = true,
            ModelCProvider = AiProvider.Anthropic,
            ModelCId = "model-c",
        };

        var created = new List<(AiProvider Provider, string ModelId)>();
        var service = new ResearchService(
            settings,
            "Sample document",
            "A short capable markdown document about the subject under study.",
            guidanceContext: GlobalGuidanceDefaults.Moral,
            skill: FolioSkillDefaults.TryGetSeed(FolioSkillDefaults.GeneralFactsId),
            factory: (provider, modelId) =>
            {
                created.Add((provider, modelId));
                return new OkClient();
            },
            pair: new ModelPair(ModelSlot.C, ModelSlot.A));

        await service.RunPrimaryResearchAsync();
        await service.RunVerificationPassAsync();

        Assert.Equal((AiProvider.Anthropic, "model-c"), created[0]);
        Assert.Equal((AiProvider.Anthropic, "model-a"), created[1]);
        Assert.Contains("C (", service.ModelALabel);
        Assert.Contains("A (", service.ModelBLabel);

        string notes = service.BuildNotesMarkdown();
        Assert.Contains("model-c", notes);
        Assert.Contains("model-a", notes);
    }

    [Fact]
    public async Task DiscussService_AskC_UsesModelCSlot()
    {
        var settings = new AppSettings
        {
            ModelCEnabled = true,
            ModelCProvider = AiProvider.OpenAi,
            ModelCId = "model-c",
        };
        var created = new List<(AiProvider Provider, string ModelId)>();
        var service = new DiscussService(
            settings,
            "Notes",
            "A short document about typed edges.",
            guidanceContext: GlobalGuidanceDefaults.Moral,
            factory: (provider, modelId) =>
            {
                created.Add((provider, modelId));
                return new OkClient("C answers.");
            });

        service.AddUserTurn("What is still unknown?");
        var turn = await service.AskModelAsync(RedTeamSpeaker.ModelC, "What is still unknown?");

        Assert.Equal(RedTeamSpeaker.ModelC, turn.Speaker);
        Assert.Equal((AiProvider.OpenAi, "model-c"), created[0]);
        Assert.Contains("C answers", turn.Text);
        Assert.Contains("Model C", service.BuildNotesMarkdown());
    }

    [Fact]
    public async Task SelectionAssist_RewriteWithC_UsesModelCSlot()
    {
        var settings = new AppSettings
        {
            ModelCEnabled = true,
            ModelCProvider = AiProvider.OpenAi,
            ModelCId = "model-c",
        };
        var created = new List<(AiProvider, string)>();
        const string doc = "Intro line.\n\nThe quick brown fox jumps.\n\nOutro line.";
        int start = doc.IndexOf("The quick", StringComparison.Ordinal);
        var service = new SelectionAssistService(
            settings,
            "Doc",
            doc,
            start,
            "The quick brown fox jumps.".Length,
            "MORAL: be kind.",
            (provider, id) =>
            {
                created.Add((provider, id));
                return new OkClient("Fast foxes leap.");
            });

        string draft = await service.RewriteAsync(RedTeamSpeaker.ModelC, "make it shorter");

        Assert.Equal("Fast foxes leap.", draft);
        Assert.Equal((AiProvider.OpenAi, "model-c"), created[0]);
        Assert.Contains("C (", service.ModelLabel(RedTeamSpeaker.ModelC));
    }

    private sealed class OkClient(string reply = "ok") : IAiClient
    {
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default) =>
            Task.FromResult(reply);

        public Task TestConnectionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["fake"]);
    }
}
