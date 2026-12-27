using System.Diagnostics;
using System.Text;
using Folio.App.Science;
using Xunit.Abstractions;

namespace Folio.Tests.Science;

public class ScienceCheckServiceTests(ITestOutputHelper output)
{
    private static readonly ScienceCheckService Service = new(ScienceCatalogTests.LoadPack());

    private static ScienceCheckReport Check(string text) => Service.Check(text, "Test.md", "Selection");

    private static ScienceCheckRow Only(string text)
    {
        ScienceCheckReport report = Check(text);
        Assert.True(report.Rows.Count == 1, report.ToMarkdown());
        return report.Rows[0];
    }

    [Fact]
    public void FalseCalculation_Disagrees_AndShowsTheLocalResult()
    {
        ScienceCheckRow row = Only("2 kg * 3 m/s^2 = 8 N");
        Assert.Equal(ScienceCheckStatus.Disagrees, row.Status);
        Assert.Equal("6 N", row.LocalResult);
        Assert.Equal("2 kg * 3 m/s^2 = 8 N", row.Claim);
    }

    [Theory]
    // Calculations
    [InlineData("2 kg * 3 m/s^2 = 6 N", "agrees")]
    [InlineData("The force is F = 2 kg × 3 m/s² = 6 N.", "agrees")]
    [InlineData("$F = 2\\,\\text{kg} \\times 3\\,\\text{m/s}^2 = 8\\,\\text{N}$", "disagrees")]
    [InlineData("10 m / 3 s = 3.33 m/s", "rounded agreement")]
    [InlineData("10 m / 3 s = 3.4 m/s", "disagrees")]
    [InlineData("2 + 2 = 5", "disagrees")]
    [InlineData("sqrt(2) = 1.414", "rounded agreement")]
    [InlineData("2 kg * 3 m/s^2 = 6 J", "unit mismatch")]
    [InlineData("3 m + 3 s = 6 m", "unit mismatch")]
    [InlineData("6 m / 3 m = 2 s", "unit mismatch")]
    [InlineData("sin(30°) = 0.5", "agrees")]
    [InlineData("12 * 12 is 144.", "agrees")]
    // Conversions
    [InlineData("100 km/h = 27.8 m/s", "rounded agreement")]
    [InlineData("100 km/h is about 28 m/s.", "rounded agreement")]
    [InlineData("25 °C = 298.15 K", "agrees")]
    [InlineData("1 eV = 1.602e-19 J", "rounded agreement")]
    [InlineData("100 km/h is ongeveer 35 m/s, dus snel.", "disagrees")]
    // Constants
    [InlineData("the speed of light is 3e8 m/s", "rounded agreement")]
    [InlineData("The speed of light in vacuum is 299,792,458 m/s.", "agrees")]
    [InlineData("De lichtsnelheid bedraagt ongeveer 300.000 km/s", "rounded agreement")]
    [InlineData("The speed of light is about 300,000 km/s.", "rounded agreement")]
    [InlineData("The speed of light is about 200,000 km/s.", "disagrees")]
    [InlineData("70 kg * g = 687 N", "rounded agreement")]
    [InlineData("log10(100) = 2", "agrees")]
    [InlineData("√2 = 1.414", "rounded agreement")]
    [InlineData("7 / 2 = 3", "disagrees")]
    [InlineData("λ = c/f = 3e8 m/s / 5e14 Hz = 600 nm", "agrees")]
    [InlineData("De lichtsnelheid bedraagt ongeveer 300000 km/s.", "rounded agreement")]
    [InlineData("The speed of light is\n3e6 m/s in a vacuum.", "disagrees")]
    [InlineData("c = 3×10⁸ m/s", "rounded agreement")]
    [InlineData("h = 6.626e-34 J s", "rounded agreement")]
    [InlineData("G = 6.674e-11 N m^2/kg^2", "rounded agreement")]
    [InlineData("g = 9.81 m/s^2", "rounded agreement")]
    [InlineData("π = 3.1415", "rounded agreement")]
    [InlineData("π ≈ 22/7", "rounded agreement")]
    [InlineData("Pi is 3.2", "disagrees")]
    [InlineData("Avogadro's number is 6.022e23", "rounded agreement")]
    [InlineData("The fine-structure constant is about 1/137.", "rounded agreement")]
    [InlineData("The electron mass is 9.11e-31 kg.", "rounded agreement")]
    [InlineData("The electron mass is 0.511 MeV/c^2.", "rounded agreement")]
    [InlineData("The speed of light is 3e8 kg.", "unit mismatch")]
    [InlineData("| speed of light | c | 3e8 m/s |", "rounded agreement")]
    // Formulas
    [InlineData("E = mc^2", "agrees")]
    [InlineData("Einstein found that $E = mc^2$ holds.", "agrees")]
    [InlineData("E_k = ½mv²", "agrees")]
    [InlineData("$a_c = \\frac{v^2}{r}$", "agrees")]
    [InlineData("(a + b)² = a² + 2ab + b²", "agrees")]
    [InlineData("Δx Δp ≥ ħ/2", "agrees")]
    [InlineData("E = mc^3", "unknown constant or formula")]
    // No verdict without grounds
    [InlineData("Newton was born in 1643", null)]
    [InlineData("The speed of light is not 5 m/s.", null)]
    [InlineData("10% of the speed of light is 3e7 m/s.", null)]
    [InlineData("The speed of light in glass is 2e8 m/s.", null)]
    [InlineData("In air, c = 343 m/s.", null)]
    [InlineData("k = 200 N/m", null)]
    [InlineData("α = 30°", null)]
    [InlineData("v = 3-5 m/s", null)]
    [InlineData("P(A) = 0.5", null)]
    [InlineData("sin(30) = 0.5", null)]
    [InlineData("The first 5 km is 3 miles shorter.", null)]
    [InlineData("1,234 * 2 = 2468", null)]
    [InlineData("5 / 0 = 7", null)]
    [InlineData("The Raspberry Pi 4 has 8 GB.", null)]
    [InlineData("```\n2 + 2 = 5\n```", null)]
    [InlineData("x = 5", null)]
    [InlineData("The ratio 16:9 = 1.78", null)]
    [InlineData("50% of 80 = 40", null)]
    [InlineData("Price: 3 for 2 = 6 euro", null)]
    [InlineData("5! = 120", null)]
    [InlineData("arcsin(0.5) = 30", null)]
    [InlineData("100 - 20% = 80", null)]
    [InlineData("1 GB = 1024 MB", null)]
    [InlineData("50% of 10^3 = 500", null)]
    [InlineData("10^3 = 1000", "agrees")]
    [InlineData("10^3 = 100", "disagrees")]
    [InlineData("10^-2 = 0.01", "agrees")]
    [InlineData("The sum 1 + 2 + 3 = 6 is easy.", "agrees")]
    [InlineData("f = 5 eV / 6.626e-34 J s = 1.21e15 Hz", "rounded agreement")]
    public void Claims(string text, string? expected)
    {
        ScienceCheckReport report = Check(text);
        if (expected is null)
        {
            Assert.True(report.Rows.Count == 0, report.ToMarkdown());
        }
        else
        {
            Assert.True(report.Rows.Count == 1 && report.Rows[0].Status.Label() == expected, report.ToMarkdown());
        }
    }

    [Theory]
    [InlineData("m = 2 kg, a = 3 m/s^2, F = m a = 6 N", ScienceCheckStatus.Agrees, "6 N")]
    [InlineData("F = ma, with m = 2 kg and a = 3 m/s^2. So F = 8 N.", ScienceCheckStatus.Disagrees, "6 N")]
    [InlineData("A ball has m = 2 kg and v = 3 m/s.\n\nE_k = ½mv² = 9 J", ScienceCheckStatus.Agrees, "9 J")]
    [InlineData("m = 2 kg v = 3 m/s\np = m v = 7 kg m/s", ScienceCheckStatus.Disagrees, "6 kg m/s")]
    [InlineData("m = 1 kg\nE = mc^2 = 9e16 J", ScienceCheckStatus.RoundedAgreement, "8.98755×10^16 J")]
    [InlineData("k = 200 N/m, x = 0.1 m, F = k x = 20 N", ScienceCheckStatus.Agrees, "20 N")]
    [InlineData("a = F/m\nF = 10 N\nm = 2 kg\na = 4 m/s^2", ScienceCheckStatus.Disagrees, "5 m/s^2")]
    [InlineData("m = 2 kg, c = 4186 J/(kg K), ΔT = 10 °C. Q = m c ΔT = 83720 J", ScienceCheckStatus.Agrees, "83720 J")]
    [InlineData("P = 1 bar, V = 0.0248 m^3, n = 1 mol, T = 300 K, so P V = n R T", ScienceCheckStatus.RoundedAgreement, "2480 J and 2494.34 J")]
    [InlineData("T = 2π√(L/g), L = 1 m, T = 2.0 s", ScienceCheckStatus.RoundedAgreement, "2.00641 s")]
    [InlineData("a = 3, b = 4, c = 6, a² + b² = c²", ScienceCheckStatus.Disagrees, "25 and 36")]
    [InlineData("- m = 2 kg\n- v = 3 m/s\n- F = m v^2/r\n- r = 3 m\n- F = 6 N", ScienceCheckStatus.Agrees, "6 N")]
    public void GivenValues_FillAFormula(string text, ScienceCheckStatus status, string local)
    {
        ScienceCheckReport report = Check(text);
        Assert.True(report.Rows.Count == 1, report.ToMarkdown());
        Assert.True(report.Rows[0].Status == status && report.Rows[0].LocalResult == local, report.ToMarkdown());
        Assert.True(report.Unchecked.Count == 0, report.ToMarkdown());
        Assert.Empty(report.OpenClaims);
    }

    [Fact]
    public void Heading_EndsGivenValues()
    {
        ScienceCheckReport report = Check("m = 2 kg\n\n## Next\n\na = 3 m/s^2\nF = m a = 9 N");
        Assert.DoesNotContain(report.Rows, r => r.Status == ScienceCheckStatus.Disagrees);
    }

    [Fact]
    public void QualitativeSentence_IsListedAsNotChecked()
    {
        ScienceCheckReport report = Check("Newton was born in 1643. The theory is elegant and widely used.");
        Assert.Empty(report.Rows);
        Assert.Equal(2, report.Unchecked.Count);
        Assert.Equal("Newton was born in 1643", report.Unchecked[0].Passage);
        Assert.Equal(2, report.OpenClaims.Count);
    }

    [Fact]
    public void Report_HasTheFixedParts_AndEscapesTables()
    {
        string markdown = Check("| light | c = 3e8 m/s |\n\n2 kg * 3 m/s^2 = 8 N. Water is wet, they say.").ToMarkdown();
        Assert.StartsWith("# Local science check", markdown);
        Assert.Contains("- Document: Test.md", markdown);
        Assert.Contains("- Pack: folio-science-pack 1.0.0", markdown);
        Assert.Contains("- Engine: local", markdown);
        Assert.Contains("- Model tokens: 0", markdown);
        Assert.Contains("a numerical check is not a proof", markdown);
        Assert.Contains("| 2 kg \\* 3 m/s^2 = 8 N | 6 N | disagrees |", markdown);
        Assert.Contains("## Lookups", markdown);
        Assert.Contains("CODATA 2022", markdown);
        Assert.Contains("## Not checked locally", markdown);
        Assert.Contains("Water is wet", markdown);
        Assert.DoesNotContain("proved", markdown);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("= = = =")]
    [InlineData("((((((((((")]
    [InlineData("a = b = = c * / ^ )(")]
    [InlineData("| | | |\n|---|---|\n")]
    [InlineData("\\frac{}{} = \\sqrt{} ≈ ^_ {}")]
    [InlineData("1e999 = 1e999, 0^-1 = 5, ln(0) = 1")]
    [InlineData("$$\n= 5\n$$")]
    public void OddInput_NeverThrows(string? text) => Assert.NotNull(Service.Check(text, "", "").ToMarkdown());

    [Fact]
    public void RandomInput_NeverThrows()
    {
        var random = new Random(20261227);
        string[] parts =
        [
            "2", "3.5", "1e8", "kg", "m", "s", "=", "≈", "*", "/", "^", "(", ")", "+", "-", "c", "E", "F", "is", "about", "the speed of light",
            " ", " ", " ", "\n", "|", ".", ",", "²", "\\frac{a}{b}", "**", "°C", "Δ", "sin(", "π", "≥", "%", "# ", "- ", "x", "_", "{", "}",
        ];
        for (int i = 0; i < 3000; i++)
        {
            var sb = new StringBuilder();
            for (int n = random.Next(1, 25); n > 0; n--)
            {
                sb.Append(parts[random.Next(parts.Length)]);
            }

            string text = sb.ToString();
            Exception? error = Record.Exception(() => Service.Check(text, "x", "y").ToMarkdown());
            Assert.True(error is null, text + "\n" + error);
        }
    }

    [Fact]
    public void Checks_StayInsideTheBudget()
    {
        const string passage =
            "The ball has m = 2 kg and v = 3 m/s. Its kinetic energy is E_k = ½mv² = 9 J, and 100 km/h = 27.8 m/s. " +
            "The speed of light is about 3e8 m/s, which nobody doubts today. In 1905 the theory was new and hard to test.\n\n";
        string small = Repeat(passage, 4_000);
        string large = Repeat(passage, 50_000);
        Check(small);

        double smallMs = Time(small);
        double largeMs = Time(large);
        output.WriteLine($"4,000 characters: {smallMs:F1} ms");
        output.WriteLine($"50,000 characters: {largeMs:F1} ms");
        Assert.True(smallMs < 100, $"4,000 characters took {smallMs:F1} ms.");
        Assert.True(largeMs < 1000, $"50,000 characters took {largeMs:F1} ms.");

        static double Time(string text)
        {
            var watch = Stopwatch.StartNew();
            Check(text).ToMarkdown();
            return watch.Elapsed.TotalMilliseconds;
        }

        static string Repeat(string text, int length)
        {
            var sb = new StringBuilder();
            while (sb.Length < length)
            {
                sb.Append(text);
            }

            return sb.ToString(0, length);
        }
    }

    [Fact]
    public void TextBeyondTheLimit_IsReported()
    {
        string text = new string('a', ScienceCheckService.MaxCharacters) + " 2 + 2 = 5";
        ScienceCheckReport report = Check(text);
        Assert.Equal(10, report.UnreadCharacters);
        Assert.Contains("Not read: the last 10 characters", report.ToMarkdown());
    }
}
