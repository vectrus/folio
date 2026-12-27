using Folio.App.Science;
using Folio.Tests.Ui;

namespace Folio.Tests.Science;

public class ScienceCalculatorTests
{
    private static readonly ScienceCalculator Calculator = new(ScienceCatalogTests.LoadPack());

    private static ScienceErrorKind ErrorOf(string expression) =>
        Assert.Throws<ScienceCalculationException>(() => Calculator.Evaluate(expression)).Kind;

    [Fact]
    public void ForceExample_IsSixNewton()
    {
        ScienceValue value = Calculator.Evaluate("2 kg * 3 m/s^2");
        Assert.Equal(6, value.Value, 12);
        Assert.Equal("N", value.Dimension.ToString());
        Assert.True(Calculator.SameKind("2 kg * 3 m/s^2", "1 N"));
    }

    [Theory]
    [InlineData("1 km/h", "m/s", 0.2777777777777778)]
    [InlineData("100 km/h", "m/s", 27.77777777777778)]
    [InlineData("25 °C", "K", 298.15)]
    [InlineData("0 K", "°C", -273.15)]
    [InlineData("1 eV", "J", 1.602176634e-19)]
    [InlineData("1 kWh", "MJ", 3.6)]
    [InlineData("1 atm", "Pa", 101325)]
    [InlineData("5 L", "cm^3", 5000)]
    [InlineData("3 meters per second", "km/h", 10.8)]
    public void Conversions(string from, string to, double expected) =>
        Assert.True(ScienceNumber.Close(expected, Calculator.Convert(from, to), 1e-12), Calculator.Convert(from, to).ToString("R"));

    [Fact]
    public void RestEnergy_ForAGivenMass()
    {
        var given = new Dictionary<string, ScienceValue> { ["m"] = Calculator.Evaluate("2 kg") };
        ScienceValue energy = Calculator.Evaluate("m c^2", given);
        Assert.Equal("J", energy.Dimension.ToString());
        Assert.True(ScienceNumber.Close(energy.Value, 2 * 299792458.0 * 299792458.0));
        Assert.Contains(energy.Constants, c => c.Id == "speed-of-light");
    }

    [Theory]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2 + 3) * 4", 20)]
    [InlineData("2^3^2", 512)]
    [InlineData("-2^2", -4)]
    [InlineData("10^-3", 0.001)]
    [InlineData("3×10⁸", 3e8)]
    [InlineData(@"3 \times 10^{8}", 3e8)]
    [InlineData("3 x 10^8", 3e8)]
    [InlineData("299 792 458", 299792458)]
    [InlineData("299,792,458", 299792458)]
    [InlineData("3,5 * 2", 7)]
    [InlineData("sqrt(16)", 4)]
    [InlineData(@"\sqrt{\frac{32}{2}}", 4)]
    [InlineData("sin(30°)", 0.5)]
    [InlineData("cos(pi)", -1)]
    [InlineData("sin(π)", 0)]
    [InlineData("ln(e)", 1)]
    [InlineData("log(1000)", 3)]
    [InlineData("exp(0)", 1)]
    [InlineData("2(3 + 4)", 14)]
    [InlineData("50% * 80", 40)]
    [InlineData("½ * 8", 4)]
    [InlineData("6 J / 2 kg", 3)]
    public void Arithmetic(string expression, double expected) =>
        Assert.Equal(expected, Calculator.Evaluate(expression).Value, 9);

    [Theory]
    [InlineData("8.314 J/(mol K)", "kg·m^2/(s^2·K·mol)")]
    [InlineData("4186 J/(kg·K)", "m^2/(s^2·K)")]
    [InlineData("3 N m", "J")]
    [InlineData("2 kg m^2 s^-2", "J")]
    [InlineData("5 m2", "m^2")]
    [InlineData("sqrt(9 m^2)", "m")]
    public void Dimensions(string expression, string expected) =>
        Assert.Equal(expected, Calculator.Evaluate(expression).Dimension.ToString());

    [Fact]
    public void Mistakes_HaveAReason_NotANumber()
    {
        Assert.Equal(ScienceErrorKind.Dimension, ErrorOf("3 m + 3 s"));
        Assert.Equal(ScienceErrorKind.Dimension, ErrorOf("ln(3 m)"));
        Assert.Equal(ScienceErrorKind.UnknownName, ErrorOf("2 * frobnicator"));
        Assert.Equal(ScienceErrorKind.Undefined, ErrorOf("5 / 0"));
        Assert.Equal(ScienceErrorKind.Undefined, ErrorOf("sqrt(-4)"));
        Assert.Equal(ScienceErrorKind.Syntax, ErrorOf("2 * (3 + 4"));
        Assert.Equal(ScienceErrorKind.Ambiguous, ErrorOf("5 km / h"));
        Assert.Equal(ScienceErrorKind.Ambiguous, ErrorOf("4186 J/kg K"));
        Assert.Equal(ScienceErrorKind.Ambiguous, ErrorOf("1,234 * 2"));
        Assert.Equal(ScienceErrorKind.Ambiguous, ErrorOf("20 °C + 5 °C"));
        Assert.Equal(
            ScienceErrorKind.Dimension,
            Assert.Throws<ScienceCalculationException>(() => Calculator.Convert("3 m", "s")).Kind);
    }

    /// <summary>The check path must stay local by construction: its source has no client to call.</summary>
    [Fact]
    public void ScienceCode_HasNoNetworkOrModelAccess()
    {
        string folder = Path.Combine(UiInventory.FindAppDirectory(), "Science");
        string[] files = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            string code = File.ReadAllText(file);
            foreach (string banned in new[] { "HttpClient", "System.Net", "IAiClient", "SlotClient", "Folio.App.Ai", "Folio.App.Search", "Process.Start" })
            {
                Assert.False(code.Contains(banned, StringComparison.Ordinal), $"{Path.GetFileName(file)} mentions {banned}.");
            }
        }
    }
}
