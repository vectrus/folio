namespace Folio.App.Science;

/// <summary>
/// Evaluates expressions, converts units, and compares kinds of quantity with the local pack.
/// </summary>
public sealed class ScienceCalculator
{
    private readonly ScienceExpressionParser _parser;

    public ScienceCalculator(ScienceCatalog catalog)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _parser = new ScienceExpressionParser(catalog.Units, catalog.Constants);
    }

    public ScienceCatalog Catalog { get; }

    internal ScienceExpressionParser Parser => _parser;

    /// <exception cref="ScienceCalculationException">The expression has no value; the message says why.</exception>
    public ScienceValue Evaluate(string expression, IReadOnlyDictionary<string, ScienceValue>? variables = null)
    {
        if (variables is not null)
        {
            variables = variables.ToDictionary(p => ScienceText.CanonicalSymbol(p.Key), p => p.Value, StringComparer.Ordinal);
        }

        return _parser.Evaluate(expression, variables);
    }

    /// <summary>The value of an expression in another unit.</summary>
    public double Convert(string expression, string unit)
    {
        ScienceValue value = Evaluate(expression);
        ScienceValue target = Evaluate("1 " + unit);
        if (target.Literal is not { HasUnit: true } literal)
        {
            throw new ScienceCalculationException(ScienceErrorKind.UnknownName, $"\"{unit}\" is not a unit Folio knows.");
        }

        if (!value.Dimension.SameAs(target.Dimension))
        {
            throw new ScienceCalculationException(
                ScienceErrorKind.Dimension,
                $"Cannot convert {Describe(value.Dimension)} to {unit}.");
        }

        return value.InUnit(literal);
    }

    public bool SameKind(string left, string right) =>
        Evaluate(left).Dimension.SameAs(Evaluate(right).Dimension);

    internal static string Describe(ScienceDimension dimension) =>
        dimension.IsNone ? "a plain number" : dimension.ToString();
}
