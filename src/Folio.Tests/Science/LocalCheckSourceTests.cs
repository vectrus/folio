using Folio.App;
using Folio.App.Ai;
using Folio.App.Library;
using Folio.App.Science;
using Xunit.Abstractions;

namespace Folio.Tests.Science;

public class LocalCheckSourceTests(ITestOutputHelper output)
{
    private const string Claim = "The box needs 3 kg * 4 m/s^2 = 15 N of force.";

    private static ScienceCheckReport Report(string text = Claim) =>
        new ScienceCheckService(ScienceCatalog.LoadDefault().Catalog!).Check(text, "Notes", "Selection");

    private static SessionSourceBag BagWith(params SessionSource[] sources)
    {
        var bag = new SessionSourceBag();
        foreach (var source in sources)
        {
            Assert.True(bag.TryAdd(source));
        }

        return bag;
    }

    [Fact]
    public void IsListedAsLocalCheck_AndTheSameReportIsAddedOnce()
    {
        var bag = BagWith(LocalCheckSource.From(Report()));
        Assert.EndsWith("(local check)", bag.Sources[0].DisplayLabel);
        Assert.False(bag.TryAdd(LocalCheckSource.From(Report())));
        Assert.True(bag.TryAdd(LocalCheckSource.From(Report("2 + 2 = 5"))));
        Assert.Empty(bag.FurtherReading);
        Assert.DoesNotContain("Local science check", bag.CombinedSearchText("Notes", "text"));
    }

    [Fact]
    public void LongBook_DoesNotPushTheReportOut()
    {
        var book = new SessionSource("Long book", SessionSourceKind.File, string.Concat(Enumerable.Repeat("A long sentence. ", 6_000)), hint: @"C:\books\long.pdf");
        var check = LocalCheckSource.From(Report());
        var bag = BagWith(book, check);

        const int max = 48_000;
        string document = new('d', 20_000);
        string sources = bag.FormatSourcesMarkdown(max / 3);
        string web = new('w', 30_000);
        var packed = PromptContextPacker.Pack(document, null, web, max, null, null, sources);
        string report = check.Markdown.Trim();

        output.WriteLine($"characters: report {report.Length}, book {book.Markdown.Length}, sources {sources.Length}, " +
                         $"after packing sources {packed.SessionSourcesMarkdown.Length}, web {web.Length} to {packed.WebSearchMarkdown.Length}");
        Assert.Contains(report, packed.SessionSourcesMarkdown);
        Assert.True(packed.WebTruncated);
        Assert.False(packed.SessionSourcesTruncated);
        Assert.Contains("(local check)", packed.SessionSourcesMarkdown);
    }

    [Theory]
    [InlineData(ResearchMode.Research)]
    [InlineData(ResearchMode.GapMap)]
    [InlineData(ResearchMode.PriorArt)]
    [InlineData(ResearchMode.ContradictionHunt)]
    [InlineData(ResearchMode.Transfer)]
    [InlineData(ResearchMode.HypothesisSheet)]
    [InlineData(ResearchMode.Synthesis)]
    public void ResearchPrompts_GetTheReportAndOneInstruction_OnlyWithACheck(ResearchMode mode)
    {
        var bag = BagWith(LocalCheckSource.From(Report()));
        ResearchService Service(string? sources, string? instruction) => new(
            new AppSettings(), "Notes", "A document about force.", mode: mode, constraintBrief: "A brief.",
            attachedNotes: "Notes.", sessionSourcesContext: sources, localCheckInstruction: instruction);

        var with = Service(bag.FormatSourcesMarkdown(20_000), LocalCheckSource.InstructionFor(bag, preferLocalCheck: true));
        foreach (string prompt in new[] { with.BuildPrimaryUserPrompt(), with.BuildVerificationUserPrompt("A said this.") })
        {
            Assert.Equal(2, prompt.Split(LocalCheckSource.Instruction).Length);
            Assert.Contains("Model tokens: 0", prompt);
            Assert.Contains("disagrees", prompt);
        }

        // Unticked, or no check attached: the prompt is what it was.
        string without = Service(null, null).BuildPrimaryUserPrompt();
        Assert.Equal(without, Service(null, LocalCheckSource.InstructionFor(new SessionSourceBag(), true)).BuildPrimaryUserPrompt());
        Assert.DoesNotContain("local science check", without, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, LocalCheckSource.InstructionFor(bag, preferLocalCheck: false));
    }

    [Fact]
    public void BlogPrompts_GetTheReportAndOneInstruction_OnlyWithACheck()
    {
        var bag = BagWith(LocalCheckSource.From(Report()));
        BlogPostService Service() => new(
            new AppSettings(), "Notes", "A document about force.", "Write about force.", null, BlogVoice.DefaultProfile("en"), "en");

        var service = Service();
        string before = service.BuildPrimaryUserPrompt();
        service.UpdateAssistContext(
            sessionSourcesContext: bag.FormatSourcesMarkdown(20_000),
            localCheckInstruction: LocalCheckSource.InstructionFor(bag, true));
        foreach (string prompt in new[] { service.BuildPrimaryUserPrompt(), service.BuildDiscussUserPrompt("Shorter, please.", null) })
        {
            Assert.Equal(2, prompt.Split(LocalCheckSource.Instruction).Length);
            Assert.Contains("disagrees", prompt);
        }

        // Removing the source removes both again.
        service.UpdateAssistContext(sessionSourcesContext: "", localCheckInstruction: "");
        Assert.Equal(before, service.BuildPrimaryUserPrompt());
        Assert.DoesNotContain("local science check", before, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SavedResearch_RestoresTheCheckAsALocalCheck()
    {
        string root = Path.Combine(Path.GetTempPath(), "Folio-local-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            var project = store.CreateProject("Force");
            var check = LocalCheckSource.From(Report());
            ResearchDossierStore.Save(
                store, project.Id, "Notes", Claim, "# Research notes\n\nFindings.", [check], [], "Research");

            var restored = Assert.Single(
                ResearchDossierStore.LoadForContinue(store, project.Id).Sources,
                s => s.Title == check.Title);
            Assert.Equal(SessionSourceKind.LocalCheck, restored.Kind);
            Assert.Contains("disagrees", restored.Markdown);
            Assert.NotEqual(string.Empty, LocalCheckSource.InstructionFor(BagWith(restored), true));
        }
        finally
        {
            GeometricMemoryStore.ResetSnapshotsForTests(root);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void SelectionResearch_GetsTheReportOnlyWhenItIsPassed()
    {
        const string doc = "Newton was born in 1643.";
        string plain = new SelectionAssistService(new AppSettings(), "Notes", doc, 0, doc.Length).BuildResearchPrompt(null, null);
        Assert.DoesNotContain("Local science check", plain);

        var report = Report(doc);
        var service = new SelectionAssistService(
            new AppSettings(), "Notes", doc, 0, doc.Length, localCheckMarkdown: report.ToMarkdown());
        string prompt = service.BuildResearchPrompt(SelectionAssistService.UncheckedClaimsQuestion(report.OpenClaims), null);
        Assert.Contains("## Local science check (calculated by Folio, not by a model)", prompt);
        Assert.Contains("- Newton was born in 1643", prompt);
        Assert.StartsWith(plain[..plain.IndexOf("Check the claims", StringComparison.Ordinal)], prompt);
    }
}
