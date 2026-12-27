using System.Globalization;
using System.Text;

namespace Folio.App.Science;

/// <summary>Where a packed value or statement comes from.</summary>
public sealed record ScienceSource(string Title, string Url, string Retrieved);

/// <summary>Exponents of the seven SI base units. Fractions occur after a square root.</summary>
public readonly record struct ScienceDimension(
    double Kg, double M, double S, double A, double K, double Mol, double Cd)
{
    public static readonly ScienceDimension None = default;

    public bool IsNone => SameAs(None);

    public static ScienceDimension operator *(ScienceDimension a, ScienceDimension b) =>
        new(a.Kg + b.Kg, a.M + b.M, a.S + b.S, a.A + b.A, a.K + b.K, a.Mol + b.Mol, a.Cd + b.Cd);

    public static ScienceDimension operator /(ScienceDimension a, ScienceDimension b) => a * b.Pow(-1);

    public ScienceDimension Pow(double p) =>
        new(Kg * p, M * p, S * p, A * p, K * p, Mol * p, Cd * p);

    public bool SameAs(ScienceDimension other)
    {
        const double eps = 1e-9;
        return Math.Abs(Kg - other.Kg) < eps && Math.Abs(M - other.M) < eps && Math.Abs(S - other.S) < eps &&
               Math.Abs(A - other.A) < eps && Math.Abs(K - other.K) < eps && Math.Abs(Mol - other.Mol) < eps &&
               Math.Abs(Cd - other.Cd) < eps;
    }

    private static readonly (string Name, ScienceDimension Dim)[] Named =
    [
        ("N", new(1, 1, -2, 0, 0, 0, 0)),
        ("J", new(1, 2, -2, 0, 0, 0, 0)),
        ("W", new(1, 2, -3, 0, 0, 0, 0)),
        ("Pa", new(1, -1, -2, 0, 0, 0, 0)),
        ("C", new(0, 0, 1, 1, 0, 0, 0)),
        ("V", new(1, 2, -3, -1, 0, 0, 0)),
        ("Ω", new(1, 2, -3, -2, 0, 0, 0)),
        ("F", new(-1, -2, 4, 2, 0, 0, 0)),
        ("T", new(1, 0, -2, -1, 0, 0, 0)),
    ];

    /// <summary>SI unit text for this dimension, for example <c>N</c> or <c>kg·m/s</c>.</summary>
    public override string ToString()
    {
        foreach (var (name, dim) in Named)
        {
            if (SameAs(dim))
            {
                return name;
            }
        }

        var top = new List<string>();
        var bottom = new List<string>();
        foreach (var (symbol, exponent) in new[] { ("kg", Kg), ("m", M), ("s", S), ("A", A), ("K", K), ("mol", Mol), ("cd", Cd) })
        {
            if (Math.Abs(exponent) < 1e-9)
            {
                continue;
            }

            double size = Math.Abs(exponent);
            string text = Math.Abs(size - 1) < 1e-9
                ? symbol
                : symbol + "^" + size.ToString("0.###", CultureInfo.InvariantCulture);
            (exponent > 0 ? top : bottom).Add(text);
        }

        if (top.Count == 0 && bottom.Count == 0)
        {
            return string.Empty;
        }

        string numerator = top.Count == 0 ? "1" : string.Join("·", top);
        return bottom.Count switch
        {
            0 => numerator,
            1 => numerator + "/" + bottom[0],
            _ => numerator + "/(" + string.Join("·", bottom) + ")",
        };
    }
}

public sealed record ScienceUnit(
    string Symbol,
    IReadOnlyList<string> Names,
    double Factor,
    double Offset,
    ScienceDimension Dimension,
    bool Prefixable,
    ScienceSource Source);

public sealed record ScienceConstant(
    string Id,
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Symbols,
    double Value,
    string ValueText,
    string Unit,
    double Uncertainty,
    bool Exact,
    IReadOnlyList<string> ContextWords,
    ScienceSource Source,
    string? Note)
{
    /// <summary>Value in SI base units.</summary>
    public double SiValue { get; init; }

    public double SiUncertainty { get; init; }

    public ScienceDimension Dimension { get; init; }

    public string DisplayValue =>
        Unit.Length > 0
            ? ValueText + " " + Unit + (Exact ? " (exact, SI)" : string.Empty)
            : ValueText + (Exact ? "…" : string.Empty);
}

/// <summary>One way of writing a formula. Left and Right are what the calculator can evaluate, when present.</summary>
public sealed record ScienceForm(string Text, string? Left, string? Right);

public sealed record ScienceFormula(
    string Id,
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<ScienceForm> Forms,
    IReadOnlyDictionary<string, string> Symbols,
    IReadOnlyList<string> Constants,
    string Unit,
    string Regime,
    bool IsIdentity,
    ScienceSource Source);

/// <summary>A search hit. Every hit shows where it comes from.</summary>
public sealed record ScienceHit(string Id, string Kind, string Name, string Statement, ScienceSource Source);

public enum ScienceCheckStatus
{
    Agrees,
    RoundedAgreement,
    Disagrees,
    UnitMismatch,
    UnknownConstantOrFormula,
    NotCheckedLocally,
}

public static class ScienceStatusText
{
    public static string Label(this ScienceCheckStatus status) => status switch
    {
        ScienceCheckStatus.Agrees => "agrees",
        ScienceCheckStatus.RoundedAgreement => "rounded agreement",
        ScienceCheckStatus.Disagrees => "disagrees",
        ScienceCheckStatus.UnitMismatch => "unit mismatch",
        ScienceCheckStatus.UnknownConstantOrFormula => "unknown constant or formula",
        _ => "not checked locally",
    };
}

public static class ScienceNumber
{
    /// <summary>Rounds to a number of significant digits.</summary>
    public static double RoundSignificant(double value, int digits)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return value;
        }

        // Going through text avoids the drift of multiplying by powers of ten.
        string text = value.ToString("E" + (Math.Clamp(digits, 1, 15) - 1), CultureInfo.InvariantCulture);
        return double.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>Cuts off after a number of significant digits.</summary>
    public static double TruncateSignificant(double value, int digits)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return value;
        }

        string text = value.ToString("E15", CultureInfo.InvariantCulture);
        int mark = text.IndexOf('E');
        int keep = (text[0] == '-' ? 1 : 0) + 1 + Math.Clamp(digits, 1, 15);
        return double.Parse(text[..Math.Min(mark, keep)] + text[mark..], CultureInfo.InvariantCulture);
    }

    public static bool Close(double a, double b, double relative = 1e-9)
    {
        if (a == b)
        {
            return true;
        }

        return Math.Abs(a - b) <= relative * Math.Max(Math.Abs(a), Math.Abs(b));
    }

    public static string Format(double value, int digits = 6)
    {
        if (value == 0)
        {
            return "0";
        }

        double size = Math.Abs(value);
        if (size < 1e12 && Close(value, Math.Round(value), 1e-13))
        {
            return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        }

        double rounded = RoundSignificant(value, digits);
        if (size is >= 1e-4 and < 1e7)
        {
            return rounded.ToString("0.###############", CultureInfo.InvariantCulture);
        }

        string[] parts = rounded.ToString("0.###############E+0", CultureInfo.InvariantCulture).Split('E');
        var sb = new StringBuilder(parts[0]);
        sb.Append("×10^").Append(parts[1].TrimStart('+'));
        return sb.ToString();
    }
}
