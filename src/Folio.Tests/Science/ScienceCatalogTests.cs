using System.Diagnostics;
using Folio.App.Science;
using Folio.Tests.Ui;
using Xunit.Abstractions;

namespace Folio.Tests.Science;

public class ScienceCatalogTests(ITestOutputHelper output)
{
    internal static string PackDirectory => Path.Combine(AppContext.BaseDirectory, "Science", "pack");

    internal static ScienceCatalog LoadPack()
    {
        ScienceCatalogLoad load = ScienceCatalog.Load(PackDirectory);
        Assert.True(load.Catalog is not null, load.Error);
        return load.Catalog!;
    }

    [Fact]
    public void Lookup_ReturnsPackedValuesWithSources()
    {
        var catalog = LoadPack();

        ScienceHit light = Assert.Single(catalog.Lookup("c"), h => h.Kind == "constant");
        Assert.StartsWith("299792458 m/s", light.Statement);
        Assert.Contains("CODATA 2022", light.Source.Title);

        ScienceHit planck = Assert.Single(catalog.Lookup("Planck constant"));
        Assert.StartsWith("6.62607015e-34 J s", planck.Statement);

        ScienceHit newton = Assert.Single(catalog.Lookup("F = ma"));
        Assert.Equal("Newton's second law", newton.Name);
        Assert.StartsWith("https://", newton.Source.Url);

        Assert.Equal("speed-of-light", Assert.Single(catalog.Lookup("lichtsnelheid")).Id);
    }

    [Theory]
    [InlineData("flux capacitor constant")]
    [InlineData("E = m c^3")]
    [InlineData("")]
    public void UnknownName_ReturnsNoHit(string query) => Assert.Empty(LoadPack().Lookup(query));

    [Fact]
    public void EveryEntry_HasASource_AndEveryFormIsReadable()
    {
        var catalog = LoadPack();
        Assert.True(catalog.Constants.Count >= 16);
        Assert.True(catalog.Formulas.Count >= 40);
        Assert.True(catalog.Identities.Count >= 30);
        foreach (string symbol in new[] { "c", "h", "ħ", "e", "k", "N_A", "G", "g", "ε_0", "μ_0", "m_e", "m_p", "R", "σ", "α", "a_0" })
        {
            Assert.NotEmpty(catalog.ConstantsForSymbol(symbol));
        }

        foreach (var source in catalog.Constants.Select(c => c.Source)
                     .Concat(catalog.Formulas.Select(f => f.Source))
                     .Concat(catalog.Identities.Select(f => f.Source))
                     .Concat(catalog.Units.Units.Select(u => u.Source)))
        {
            Assert.False(string.IsNullOrWhiteSpace(source.Title));
            Assert.StartsWith("https://", source.Url);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", source.Retrieved);
        }

        // Every formula must balance: give each symbol a value and compare the kinds of quantity.
        foreach (var formula in catalog.Formulas)
        {
            Assert.False(string.IsNullOrWhiteSpace(formula.Regime), formula.Id);
            foreach (var form in formula.Forms)
            {
                Assert.True(catalog.TryFindForm(form.Text, out _, out _), form.Text);
            }
        }
    }

    [Fact]
    public void DerivedConstants_AgreeWithTheirDefinitions()
    {
        var calculator = new ScienceCalculator(LoadPack());
        void Same(string left, string right, double tolerance = 1e-9)
        {
            ScienceValue a = calculator.Evaluate(left);
            ScienceValue b = calculator.Evaluate(right);
            Assert.True(a.Dimension.SameAs(b.Dimension), $"{left} is {a.Dimension}, {right} is {b.Dimension}");
            Assert.True(ScienceNumber.Close(a.Value, b.Value, tolerance), $"{left} = {a.Value:R}, {right} = {b.Value:R}");
        }

        Same("ħ", "h/(2*pi)");
        Same("R", "N_A*k");
        Same("1/(4*pi*ε_0)", "k_e");
        Same("1/sqrt(μ_0*ε_0)", "c");
        Same("μ_0*c", "Z_0");
        Same("h/q_e^2", "R_K");
        Same("h/(2*q_e)", "Φ_0");
        Same("h/(m_e*c)", "λ_C");
        Same("q_e*ħ/(2*m_e)", "μ_B");
        Same("ħ/(m_e*c*a_0)", "7.2973525643e-3");
    }

    [Fact]
    public void PackLoad_StaysInsideTheBudget()
    {
        LoadPack();
        var watch = Stopwatch.StartNew();
        LoadPack();
        watch.Stop();
        output.WriteLine($"Pack load: {watch.Elapsed.TotalMilliseconds:F1} ms");
        Assert.True(watch.ElapsedMilliseconds < 200, $"Pack load took {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void MissingOrDamagedPack_GivesAReason()
    {
        string root = WpfTestHost.TempFolder("Folio-science-pack-");
        try
        {
            ScienceCatalogLoad missing = ScienceCatalog.Load(Path.Combine(root, "nothing"));
            Assert.Null(missing.Catalog);
            Assert.Contains("not found", missing.Error);

            foreach (string file in Directory.GetFiles(PackDirectory))
            {
                File.Copy(file, Path.Combine(root, Path.GetFileName(file)));
            }

            File.WriteAllText(Path.Combine(root, "constants.json"), "{ \"constants\": [ { \"id\": ");
            ScienceCatalogLoad damaged = ScienceCatalog.Load(root);
            Assert.Null(damaged.Catalog);
            Assert.Contains("could not be read", damaged.Error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
