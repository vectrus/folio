namespace Folio.App.Science;

/// <summary>Unit symbols, names, and SI prefixes from the pack.</summary>
public sealed class ScienceUnits
{
    private readonly Dictionary<string, ScienceUnit> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScienceUnit> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ScienceUnit> _prefixed = new(StringComparer.Ordinal);

    public ScienceUnits(IReadOnlyList<ScienceUnit> units, IReadOnlyDictionary<string, double> prefixes)
    {
        Units = units;
        foreach (var unit in units)
        {
            _exact.TryAdd(unit.Symbol, unit);
            foreach (string name in unit.Names)
            {
                // Short names such as "l" are symbols, so their case matters.
                if (name.Length <= 2)
                {
                    _exact.TryAdd(name, unit);
                }
                else
                {
                    _names.TryAdd(name, unit);
                }
            }
        }

        foreach (var unit in units.Where(u => u.Prefixable))
        {
            var symbols = unit.Names.Where(n => n.Length == 1).Prepend(unit.Symbol);
            foreach (string symbol in symbols)
            {
                foreach (var (prefix, scale) in prefixes)
                {
                    _prefixed.TryAdd(prefix + symbol, Scaled(unit, prefix + symbol, scale));
                }
            }
        }

        foreach (var (word, prefix) in WordPrefixes)
        {
            if (!prefixes.TryGetValue(prefix, out double scale))
            {
                continue;
            }

            foreach (var unit in units.Where(u => u.Prefixable))
            {
                foreach (string name in unit.Names.Where(n => n.Length > 2))
                {
                    _names.TryAdd(word + name, Scaled(unit, prefix + unit.Symbol, scale));
                }
            }
        }
    }

    private static readonly (string Word, string Prefix)[] WordPrefixes =
    [
        ("nano", "n"), ("micro", "μ"), ("milli", "m"), ("centi", "c"), ("deci", "d"),
        ("kilo", "k"), ("mega", "M"), ("giga", "G"), ("tera", "T"),
    ];

    public IReadOnlyList<ScienceUnit> Units { get; }

    public bool TryGet(string text, out ScienceUnit unit) =>
        _exact.TryGetValue(text, out unit!) ||
        _prefixed.TryGetValue(text, out unit!) ||
        (text.Length > 2 && _names.TryGetValue(text, out unit!));

    private static ScienceUnit Scaled(ScienceUnit unit, string symbol, double scale) =>
        unit with { Symbol = symbol, Names = [], Factor = unit.Factor * scale, Prefixable = false };
}
