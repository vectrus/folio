using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Folio.App.Science;

public sealed record ScienceCatalogLoad(ScienceCatalog? Catalog, string? Error);

/// <summary>
/// The bundled science pack: constants, units, formulas, and identities with their sources.
/// Reads local files only. Lookup is exact name, alias, or symbol matching, not geometric memory.
/// </summary>
public sealed class ScienceCatalog
{
    private static readonly object Gate = new();
    private static ScienceCatalogLoad? _cached;
    private static string? _directoryForTests;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    private readonly Dictionary<string, List<ScienceConstant>> _bySymbol = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ScienceFormula Formula, ScienceForm Form)> _byForm = new(StringComparer.Ordinal);

    private readonly HashSet<string> _formEndings = new(StringComparer.Ordinal);

    private ScienceCatalog(
        string packId,
        string version,
        ScienceUnits units,
        IReadOnlyList<ScienceConstant> constants,
        IReadOnlyList<ScienceFormula> formulas,
        IReadOnlyList<ScienceFormula> identities)
    {
        PackId = packId;
        Version = version;
        Units = units;
        Formulas = formulas;
        Identities = identities;

        // Units exist now, so constant values can be converted to SI once.
        var parser = new ScienceExpressionParser(units, constants: null);
        Constants = constants.Select(c =>
        {
            if (c.Unit.Length == 0)
            {
                return c with { SiValue = c.Value, SiUncertainty = c.Uncertainty };
            }

            ScienceValue unit = parser.Evaluate("1 " + c.Unit);
            return c with
            {
                SiValue = c.Value * unit.Value,
                SiUncertainty = c.Uncertainty * unit.Value,
                Dimension = unit.Dimension,
            };
        }).ToList();

        foreach (var constant in Constants)
        {
            foreach (string symbol in constant.Symbols.Select(ScienceText.CanonicalSymbol).Distinct())
            {
                if (!_bySymbol.TryGetValue(symbol, out var list))
                {
                    _bySymbol[symbol] = list = [];
                }

                list.Add(constant);
            }
        }

        foreach (var formula in formulas.Concat(identities))
        {
            foreach (var form in formula.Forms)
            {
                string canonical = ScienceText.CanonicalFormula(form.Text);
                _byForm.TryAdd(canonical, (formula, form));
                _formEndings.Add(canonical[Math.Max(0, canonical.IndexOfAny(['=', '≥', '≤']))..]);
            }
        }
    }

    public string PackId { get; }
    public string Version { get; }
    public string PackLabel => PackId + " " + Version;
    public ScienceUnits Units { get; }
    public IReadOnlyList<ScienceConstant> Constants { get; }
    public IReadOnlyList<ScienceFormula> Formulas { get; }
    public IReadOnlyList<ScienceFormula> Identities { get; }

    public static string DefaultDirectory =>
        _directoryForTests ?? Path.Combine(AppContext.BaseDirectory, "Science", "pack");

    /// <summary>Loads the bundled pack once. A missing or damaged pack gives a reason, never an exception.</summary>
    public static ScienceCatalogLoad LoadDefault()
    {
        lock (Gate)
        {
            if (_cached?.Catalog is null)
            {
                _cached = Load(DefaultDirectory);
            }

            return _cached;
        }
    }

    internal static void UseDirectoryForTests(string? directory)
    {
        lock (Gate)
        {
            _directoryForTests = directory;
            _cached = null;
        }
    }

    public static ScienceCatalogLoad Load(string directory)
    {
        try
        {
            var manifest = Read<ManifestFile>(directory, "pack.json");
            var constantsFile = Read<ConstantsFile>(directory, "constants.json");
            var unitsFile = Read<UnitsFile>(directory, "units.json");
            var formulasFile = Read<FormulasFile>(directory, "formulas.json");
            var identitiesFile = Read<IdentitiesFile>(directory, "identities.json");

            ScienceSource Source(string? key) =>
                key is not null && manifest.Sources.TryGetValue(key, out var source)
                    ? source
                    : throw new InvalidDataException($"unknown source \"{key}\"");

            var units = unitsFile.Units
                .Select(u => new ScienceUnit(
                    u.Symbol, u.Names, u.Factor, u.Offset, ToDimension(u.Dim), u.Prefixable,
                    Source(u.Source ?? unitsFile.Source)))
                .ToList();
            var constants = constantsFile.Constants
                .Select(c => new ScienceConstant(
                    c.Id, c.Name, c.Aliases, c.Symbols, ParseNumber(c.Value), c.Value, c.Unit,
                    ParseNumber(c.Uncertainty), c.Exact, c.ContextWords, Source(c.Source), c.Note))
                .ToList();
            var formulas = formulasFile.Formulas.Select(f => ToFormula(f, isIdentity: false)).ToList();
            var identities = identitiesFile.Identities.Select(f => ToFormula(f, isIdentity: true)).ToList();

            if (constants.Count == 0 || units.Count == 0 || formulas.Count == 0)
            {
                throw new InvalidDataException("the pack is empty");
            }

            return new ScienceCatalogLoad(
                new ScienceCatalog(
                    manifest.Id, manifest.Version, new ScienceUnits(units, unitsFile.Prefixes),
                    constants, formulas, identities),
                null);

            ScienceFormula ToFormula(FormulaEntry f, bool isIdentity) => new(
                f.Id, f.Name, f.Aliases, f.Forms.Select(ToForm).ToList(), f.Symbols, f.Constants,
                f.Unit, f.Regime, isIdentity, Source(f.Source));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ScienceCatalogLoad(
                null, $"The local science pack was not found in \"{directory}\". Reinstall Folio to restore it.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or
                                       UnauthorizedAccessException or FormatException or ScienceCalculationException)
        {
            return new ScienceCatalogLoad(
                null, $"The local science pack could not be read: {ex.Message} Reinstall Folio to restore it.");
        }
    }

    /// <summary>Constants written with this symbol. A symbol can have several meanings, for example <c>k</c>.</summary>
    public IReadOnlyList<ScienceConstant> ConstantsForSymbol(string symbol) =>
        _bySymbol.TryGetValue(ScienceText.CanonicalSymbol(symbol), out var list) ? list : [];

    /// <summary>Quick test: some packed form has this right side, with its relation sign, in canonical spelling.</summary>
    internal bool HasFormEnding(string canonical) => _formEndings.Contains(canonical);

    /// <summary>A formula or identity written exactly like one of the packed forms, ignoring spaces and dots.</summary>
    public bool TryFindForm(string text, out ScienceFormula formula, out ScienceForm form)
    {
        if (_byForm.TryGetValue(ScienceText.CanonicalFormula(text), out var hit))
        {
            (formula, form) = hit;
            return true;
        }

        formula = null!;
        form = null!;
        return false;
    }

    /// <summary>Finds entries by exact name, alias, symbol, or formula text. No hit means no hit.</summary>
    public IReadOnlyList<ScienceHit> Lookup(string? text)
    {
        string query = (text ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            return [];
        }

        var hits = new List<ScienceHit>();
        hits.AddRange(Constants
            .Where(c => Same(c.Name, query) || c.Aliases.Any(a => Same(a, query)))
            .Concat(ConstantsForSymbol(query))
            .Distinct()
            .Select(ToHit));
        hits.AddRange(Formulas.Concat(Identities)
            .Where(f => Same(f.Name, query) || f.Aliases.Any(a => Same(a, query)))
            .Select(ToHit));
        if (TryFindForm(query, out var formula, out _))
        {
            hits.Add(ToHit(formula));
        }

        if (Units.TryGet(query, out var unit))
        {
            hits.Add(ToHit(unit));
        }

        return hits.DistinctBy(h => h.Kind + ":" + h.Id).ToList();
    }

    /// <summary>Lookup first, then entries whose name or alias contains every word of the query.</summary>
    public IReadOnlyList<ScienceHit> Search(string? text, int limit = 20)
    {
        string[] words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [];
        }

        bool Matches(string name, IReadOnlyList<string> aliases) =>
            aliases.Prepend(name).Any(n => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)));

        return Lookup(text)
            .Concat(Constants.Where(c => Matches(c.Name, c.Aliases)).Select(ToHit))
            .Concat(Formulas.Concat(Identities).Where(f => Matches(f.Name, f.Aliases)).Select(ToHit))
            .DistinctBy(h => h.Kind + ":" + h.Id)
            .Take(Math.Max(1, limit))
            .ToList();
    }

    internal static ScienceHit ToHit(ScienceConstant c) => new(
        c.Id, "constant", c.Name, c.DisplayValue + (c.Note is null ? string.Empty : ". " + c.Note), c.Source);

    internal static ScienceHit ToHit(ScienceFormula f) => new(
        f.Id, f.IsIdentity ? "identity" : "formula", f.Name, f.Forms[0].Text + ". Holds for: " + f.Regime, f.Source);

    private static ScienceHit ToHit(ScienceUnit u) => new(
        u.Symbol, "unit", u.Names.Count > 0 ? u.Names[0] : u.Symbol,
        u.Offset != 0
            ? $"K = {u.Symbol} + {ScienceNumber.Format(u.Offset, 9)}"
            : $"1 {u.Symbol} = {ScienceNumber.Format(u.Factor, 12)} {u.Dimension}".TrimEnd(),
        u.Source);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static T Read<T>(string directory, string file) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(directory, file)), JsonOptions)
        ?? throw new InvalidDataException($"{file} is empty.");

    private static double ParseNumber(string text) =>
        double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static ScienceForm ToForm(string text)
    {
        string[] parts = text.Split('|');
        if (parts.Length == 1)
        {
            return new ScienceForm(text.Trim(), null, null);
        }

        string[] sides = parts[1].Split("==");
        return sides.Length == 2
            ? new ScienceForm(parts[0].Trim(), sides[0].Trim(), sides[1].Trim())
            : throw new InvalidDataException($"formula form \"{text}\" is not readable");
    }

    private static ScienceDimension ToDimension(Dictionary<string, double> dim)
    {
        double Of(string key) => dim.GetValueOrDefault(key);
        return new ScienceDimension(Of("kg"), Of("m"), Of("s"), Of("A"), Of("K"), Of("mol"), Of("cd"));
    }

    private sealed class ManifestFile
    {
        public required string Id { get; set; }
        public required string Version { get; set; }
        public required Dictionary<string, ScienceSource> Sources { get; set; }
    }

    private sealed class ConstantsFile
    {
        public required List<ConstantEntry> Constants { get; set; }
    }

    private sealed class ConstantEntry
    {
        public required string Id { get; set; }
        public required string Name { get; set; }
        public List<string> Aliases { get; set; } = [];
        public List<string> Symbols { get; set; } = [];
        public required string Value { get; set; }
        public string Unit { get; set; } = "";
        public string Uncertainty { get; set; } = "0";
        public bool Exact { get; set; }
        public List<string> ContextWords { get; set; } = [];
        public string? Source { get; set; }
        public string? Note { get; set; }
    }

    private sealed class UnitsFile
    {
        public string? Source { get; set; }
        public required Dictionary<string, double> Prefixes { get; set; }
        public required List<UnitEntry> Units { get; set; }
    }

    private sealed class UnitEntry
    {
        public required string Symbol { get; set; }
        public List<string> Names { get; set; } = [];
        public double Factor { get; set; }
        public double Offset { get; set; }
        public Dictionary<string, double> Dim { get; set; } = [];
        public bool Prefixable { get; set; }
        public string? Source { get; set; }
    }

    private sealed class FormulasFile
    {
        public required List<FormulaEntry> Formulas { get; set; }
    }

    private sealed class IdentitiesFile
    {
        public required List<FormulaEntry> Identities { get; set; }
    }

    private sealed class FormulaEntry
    {
        public required string Id { get; set; }
        public required string Name { get; set; }
        public List<string> Aliases { get; set; } = [];
        public required List<string> Forms { get; set; }
        public Dictionary<string, string> Symbols { get; set; } = [];
        public List<string> Constants { get; set; } = [];
        public string Unit { get; set; } = "";
        public string Regime { get; set; } = "";
        public string? Source { get; set; }
    }
}
