using System.Globalization;
using System.Text.RegularExpressions;

namespace Folio.App.Science;

public enum ScienceErrorKind
{
    Syntax,
    UnknownName,
    Dimension,
    Undefined,
    Ambiguous,
}

/// <summary>The calculator could not give a value. The message is written for the person reading the report.</summary>
public sealed class ScienceCalculationException(ScienceErrorKind kind, string message) : Exception(message)
{
    public ScienceErrorKind Kind { get; } = kind;
}

/// <summary>A written number: how many digits it shows, and in which unit.</summary>
/// <param name="WrittenDigits">Digits as written. <c>300000</c> has six.</param>
/// <param name="CertainDigits">Digits without trailing zeros of a whole number. <c>300000</c> has one.</param>
public sealed record ScienceLiteral(
    int WrittenDigits, int CertainDigits, string UnitText, double UnitFactor, double UnitOffset, bool HasUnit)
{
    /// <summary>
    /// <c>300.000</c> and <c>300,000</c> mean three hundred or three hundred thousand, depending on the language.
    /// This factor gives the other reading. Zero when there is only one.
    /// </summary>
    public double AlternativeScale { get; init; }

    public int AlternativeDigits { get; init; }
}

/// <summary>A value in SI base units, with the facts a comparison needs.</summary>
public sealed record ScienceValue(double Value, ScienceDimension Dimension)
{
    /// <summary>Set only when the whole expression is one written number, with or without a unit.</summary>
    public ScienceLiteral? Literal { get; init; }

    /// <summary>A temperature in °C. It converts, but it cannot be multiplied or added.</summary>
    internal bool IsCelsius { get; init; }

    /// <summary>Built from written numbers only, so a following letter is read as a unit.</summary>
    internal bool IsNumeric { get; init; }

    public bool HasOperator { get; init; }
    public bool HasNumber { get; init; }

    /// <summary>At least one part has a unit, also when the units cancel.</summary>
    public bool HasUnit { get; init; }

    /// <summary>The unit letter is also a value given in the text, as in <c>2 m</c> after <c>m = 3 kg</c>.</summary>
    public bool UnitMayBeValue { get; init; }

    public bool UsedAngleWithoutUnit { get; init; }
    public IReadOnlyList<ScienceConstant> Constants { get; init; } = [];

    /// <summary>Fewest certain digits of the numbers in the expression, for claims such as <c>1/137</c>.</summary>
    public int FewestDigits { get; init; } = int.MaxValue;

    public double InUnit(ScienceLiteral literal) => (Value - literal.UnitOffset) / literal.UnitFactor;
}

internal enum ScienceTokenKind
{
    Number,
    Name,
    Operator,
    Equals,
    Other,
}

internal sealed record ScienceToken(ScienceTokenKind Kind, string Text, int Start, int End, bool SpaceBefore)
{
    public double Value { get; init; }
    public int WrittenDigits { get; init; }
    public int CertainDigits { get; init; }
    public bool AmbiguousNumber { get; init; }
    public double AlternativeScale { get; init; }
    public int AlternativeDigits { get; init; }
    public bool Approximate { get; init; }

    public bool Is(char op) => Kind == ScienceTokenKind.Operator && Text[0] == op;
}

/// <summary>
/// Reads and evaluates arithmetic with units. Runs in this process; it has no network or model access.
/// </summary>
internal sealed partial class ScienceExpressionParser
{
    internal const string AngleFunctions = "sin cos tan";

    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal)
    {
        "sqrt", "sin", "cos", "tan", "ln", "log", "log10", "exp", "abs",
    };

    /// <summary>
    /// Single letters that may stand for a constant inside a calculation. Other letters, such as F or b,
    /// usually are quantities of the author, so they need a full name.
    /// </summary>
    private static readonly Dictionary<string, string> ExpressionSymbols = new(StringComparer.Ordinal)
    {
        ["c"] = "speed-of-light", ["h"] = "planck", ["ħ"] = "reduced-planck", ["G"] = "gravitation",
        ["g"] = "standard-gravity", ["k"] = "boltzmann", ["R"] = "gas-constant", ["e"] = "euler", ["π"] = "pi",
    };

    /// <summary>Unit symbols that are also ordinary words after a unit: "5 N as", "3 h am".</summary>
    private static readonly HashSet<string> ProseUnits = new(StringComparer.Ordinal) { "as", "am", "pm", "ton", "min" };

    private const string GroupSpace = "\u00A0\u2009\u202F'";

    [GeneratedRegex(@"\G(?:(?<thousands>\d{1,3}(?:,\d{3}){2,}(?:\.\d+)?)" +
        @"|(?<dots>\d{1,3}(?:\.\d{3}){2,}(?:,\d+)?)" +
        @"|(?<spaced>\d{1,3}(?:(?: \d{3}){2,}|(?:[" + GroupSpace + @"]\d{3})+)(?!\d)(?:[.,]\d+)?)" +
        @"|(?<plain>\d+(?:[.,]\d+(?:[" + GroupSpace + @"]\d{1,3})*)?|\.\d+))" +
        @"(?:\(\d+\)(?=\s*(?:[eE][+-]?\d|\*\s*10)))?" +
        @"(?<exp>[eE][+-]?\d+(?![\p{L}\d]))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex NumberRegex { get; }

    [GeneratedRegex(@"\G\s*\*\s*10\s*\^\s*(?:\(\s*(?<exp>[+-]?\d+)\s*\)|(?<exp>[+-]?\d+))",
        RegexOptions.CultureInvariant)]
    private static partial Regex PowerOfTenRegex { get; }

    [GeneratedRegex(@"\G\s*\^\s*(?:\(\s*(?<exp>[+-]?\d+)\s*\)|(?<exp>[+-]?\d+))(?!\s*[\^.,]\d)",
        RegexOptions.CultureInvariant)]
    private static partial Regex BarePowerRegex { get; }

    [GeneratedRegex(@"^[1-9]\d{0,2},\d{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex AmbiguousNumberRegex { get; }
    [GeneratedRegex(@"^[1-9]\d{0,2}\.\d{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex MaybeThousandsRegex { get; }
    [GeneratedRegex(@"\G(?:°C|℃|°|π(?![\d_])|[\p{L}∞][\p{L}\d_∞]*)", RegexOptions.CultureInvariant)]
    private static partial Regex NameRegex { get; }

    private readonly ScienceUnits _units;
    private readonly Dictionary<string, ScienceConstant>? _constants;
    private readonly IReadOnlyList<ScienceConstant> _all;

    public ScienceExpressionParser(ScienceUnits units, IReadOnlyList<ScienceConstant>? constants)
    {
        _units = units;
        _all = constants ?? [];
        if (constants is not null)
        {
            _constants = new Dictionary<string, ScienceConstant>(StringComparer.Ordinal);
            foreach (var (symbol, id) in ExpressionSymbols)
            {
                if (constants.FirstOrDefault(c => c.Id == id) is { } constant)
                {
                    _constants[symbol] = constant;
                }
            }

            // Symbols with an index, such as m_e or N_A, are specific enough.
            foreach (var constant in constants)
            {
                foreach (string symbol in constant.Symbols.Where(s => s.Contains('_')))
                {
                    _constants.TryAdd(ScienceText.CanonicalSymbol(symbol), constant);
                }
            }
        }
    }

    public static bool IsFunction(string name) => Functions.Contains(name);

    public bool IsConstantSymbol(string name) =>
        _constants?.ContainsKey(ScienceText.CanonicalSymbol(name)) == true;

    public bool IsUnit(string name) => TryUnit(name, out _, out _);

    public static List<ScienceToken> Tokenize(string text, int start, int end)
    {
        var tokens = new List<ScienceToken>();
        int i = start;
        while (i < end)
        {
            int before = i;
            while (i < end && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i >= end)
            {
                break;
            }

            bool space = i > before || i == start;
            char c = text[i];
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < end && char.IsAsciiDigit(text[i + 1])))
            {
                Match m = NumberRegex.Match(text, i);
                if (m.Success && m.Index + m.Length <= end)
                {
                    bool afterPower = tokens.Count > 0 && tokens[^1].Is('^');
                    ScienceToken number = ReadNumber(text, m, space, afterPower, end);
                    tokens.Add(number);
                    i = number.End;
                    continue;
                }
            }

            Match name = NameRegex.Match(text, i);
            if (name.Success && name.Index + name.Length <= end)
            {
                tokens.Add(new ScienceToken(ScienceTokenKind.Name, name.Value, i, i + name.Length, space));
                i += name.Length;
                continue;
            }

            string two = i + 1 < end ? text.Substring(i, 2) : string.Empty;
            if (two is "<=" or ">=" or "!=" or "=>" or "->" or "+-")
            {
                tokens.Add(new ScienceToken(ScienceTokenKind.Other, two, i, i + 2, space));
                i += 2;
                continue;
            }

            if (two is "==" or ":=" or "~=")
            {
                tokens.Add(new ScienceToken(ScienceTokenKind.Equals, two, i, i + 2, space) { Approximate = two == "~=" });
                i += 2;
                continue;
            }

            var kind = c switch
            {
                '=' or '≈' or '≃' or '≅' => ScienceTokenKind.Equals,
                '+' or '-' or '*' or '/' or '^' or '(' or ')' or '%' => ScienceTokenKind.Operator,
                _ => ScienceTokenKind.Other,
            };
            tokens.Add(new ScienceToken(kind, c.ToString(), i, i + 1, space) { Approximate = kind == ScienceTokenKind.Equals && c != '=' });
            i++;
        }

        return tokens;
    }

    private static ScienceToken ReadNumber(string text, Match m, bool space, bool afterPower, int end)
    {
        string raw;
        if (m.Groups["thousands"].Success)
        {
            raw = m.Groups["thousands"].Value.Replace(",", string.Empty);
        }
        else if (m.Groups["dots"].Success)
        {
            raw = m.Groups["dots"].Value.Replace(".", string.Empty).Replace(',', '.');
        }
        else
        {
            string digits = m.Groups["spaced"].Success ? m.Groups["spaced"].Value : m.Groups["plain"].Value;
            raw = string.Concat(digits.Where(ch => ch != ' ' && !GroupSpace.Contains(ch))).Replace(',', '.');
        }

        int length = m.Length;
        string exponent = m.Groups["exp"].Success ? m.Groups["exp"].Value[1..] : string.Empty;
        if (raw == "10" && exponent.Length == 0 && !afterPower)
        {
            // A bare power of ten is a number as well: 10^8 m.
            Match power = BarePowerRegex.Match(text, m.Index + m.Length);
            if (power.Success && power.Index + power.Length <= end)
            {
                exponent = power.Groups["exp"].Value;
                length += power.Length;
                raw = "1";
            }
        }

        bool ambiguous = m.Groups["plain"].Success && AmbiguousNumberRegex.IsMatch(m.Groups["plain"].Value);
        bool thousandsPoint = m.Groups["plain"].Success && MaybeThousandsRegex.IsMatch(m.Groups["plain"].Value);
        if (ambiguous)
        {
            raw = raw.Replace(".", string.Empty);
        }

        if (exponent.Length == 0 && !afterPower)
        {
            // a × 10^b is one number, so its digits and its order of operations are right.
            Match power = PowerOfTenRegex.Match(text, m.Index + m.Length);
            if (power.Success && power.Index + power.Length <= end)
            {
                exponent = power.Groups["exp"].Value;
                length += power.Length;
            }
        }

        string shown = raw.Replace(".", string.Empty).TrimStart('0');
        int written = Math.Max(1, shown.Length);
        int certain = raw.Contains('.') || exponent.Length > 0 ? written : Math.Max(1, shown.TrimEnd('0').Length);
        double value = double.Parse(
            exponent.Length == 0 ? raw : raw + "e" + exponent, NumberStyles.Float, CultureInfo.InvariantCulture);
        return new ScienceToken(ScienceTokenKind.Number, m.Value, m.Index, m.Index + length, space)
        {
            Value = value,
            WrittenDigits = written,
            CertainDigits = certain,
            AmbiguousNumber = ambiguous,
            AlternativeScale = ambiguous ? 0.001 : thousandsPoint ? 1000 : 0,
            AlternativeDigits = thousandsPoint ? Math.Max(1, shown.TrimEnd('0').Length) : written,
        };
    }

    public ScienceValue Evaluate(string expression, IReadOnlyDictionary<string, ScienceValue>? variables = null)
    {
        string text = ScienceText.NormalizeExpression(expression);
        List<ScienceToken> tokens = Tokenize(text, 0, text.Length);
        return Evaluate(tokens, 0, tokens.Count, variables);
    }

    public ScienceValue Evaluate(
        IReadOnlyList<ScienceToken> tokens,
        int start,
        int end,
        IReadOnlyDictionary<string, ScienceValue>? variables = null)
    {
        if (start >= end)
        {
            throw new ScienceCalculationException(ScienceErrorKind.Syntax, "There is nothing to calculate.");
        }

        var run = new Run(this, tokens, start, end, variables);
        return run.Execute();
    }

    private bool TryUnit(string name, out ScienceUnit unit, out int exponent)
    {
        exponent = 1;
        if (_units.TryGet(name, out unit))
        {
            return true;
        }

        // "m2" and "cm3" are common ways to write a square or cube.
        if (name.Length > 1 && name[^1] is '2' or '3' or '4' && _units.TryGet(name[..^1], out unit))
        {
            exponent = name[^1] - '0';
            return true;
        }

        return false;
    }

    /// <summary>One evaluation. Recursive descent over a range of tokens.</summary>
    private sealed class Run(
        ScienceExpressionParser owner,
        IReadOnlyList<ScienceToken> tokens,
        int start,
        int end,
        IReadOnlyDictionary<string, ScienceValue>? variables)
    {
        private readonly List<ScienceConstant> _used = [];
        private int _position = start;
        private int _depth;
        private int _fewestDigits = int.MaxValue;
        private bool _hasOperator;
        private bool _hasNumber;
        private bool _hasUnit;
        private bool _inExponent;
        private bool _angleWithoutUnit;
        private string? _unitOrValue;
        private string? _ambiguousNumber;

        private ScienceToken? Current => _position < end ? tokens[_position] : null;

        private ScienceToken? Next => _position + 1 < end ? tokens[_position + 1] : null;

        public ScienceValue Execute()
        {
            ScienceValue value = Sum();
            if (Current is { } rest)
            {
                throw Syntax($"\"{rest.Text}\" was not expected here.");
            }

            if (double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                throw new ScienceCalculationException(ScienceErrorKind.Undefined, "The result is not a finite number.");
            }

            if (_ambiguousNumber is not null && value.Literal is null)
            {
                throw new ScienceCalculationException(
                    ScienceErrorKind.Ambiguous,
                    $"\"{_ambiguousNumber}\" can mean thousands or decimals. Write it without the comma, or with a point.");
            }

            if (_unitOrValue is not null && value.Literal is null)
            {
                throw new ScienceCalculationException(
                    ScienceErrorKind.Ambiguous,
                    $"\"{_unitOrValue}\" can be a unit or the value given in the text. Write × between a number and a value.");
            }

            return value with
            {
                Constants = _used.Distinct().ToList(),
                HasOperator = _hasOperator,
                HasNumber = _hasNumber,
                HasUnit = _hasUnit,
                UnitMayBeValue = _unitOrValue is not null,
                UsedAngleWithoutUnit = _angleWithoutUnit,
                FewestDigits = _fewestDigits,
            };
        }

        private ScienceValue Sum()
        {
            if (++_depth > 60)
            {
                throw Syntax("The expression is nested too deeply.");
            }

            ScienceValue left = Product();
            while (Current is { } op && (op.Is('+') || op.Is('-')))
            {
                _position++;
                _hasOperator = true;
                ScienceValue right = Product();
                if (left.IsCelsius || right.IsCelsius)
                {
                    throw Celsius();
                }

                if (right.Literal?.UnitText == "%" && left.Literal?.UnitText != "%")
                {
                    throw new ScienceCalculationException(
                        ScienceErrorKind.Ambiguous, "Adding or subtracting a percentage can mean two things. Write it as a product.");
                }

                if (!left.Dimension.SameAs(right.Dimension))
                {
                    throw new ScienceCalculationException(
                        ScienceErrorKind.Dimension,
                        $"Cannot {(op.Is('+') ? "add" : "subtract")} {Kind(left)} and {Kind(right)}.");
                }

                left = new ScienceValue(op.Is('+') ? left.Value + right.Value : left.Value - right.Value, left.Dimension)
                {
                    IsNumeric = left.IsNumeric && right.IsNumeric,
                };
            }

            _depth--;
            return left;
        }

        private ScienceValue Product()
        {
            ScienceValue left = Signed();
            while (Current is { } token)
            {
                if (token.Is('*') || token.Is('/'))
                {
                    _position++;
                    _hasOperator = true;
                    ScienceValue right = Signed(unitAllowed: left.IsNumeric, afterSlash: token.Is('/'));
                    left = Combine(left, right, divide: token.Is('/'));
                    continue;
                }

                // A letter or bracket straight after a value is a product, as in m c^2 or 2(3 + 4).
                bool bracket = token.Is('(') && (left.IsNumeric || token.SpaceBefore || tokens[_position - 1].Is(')'));
                if (token.Kind != ScienceTokenKind.Name && !bracket)
                {
                    break;
                }

                if (left.IsNumeric && left.Dimension.IsNone && token.Kind == ScienceTokenKind.Name &&
                    TryUnitChain(out ScienceValue unit, out _))
                {
                    _hasUnit = true;
                    left = new ScienceValue(left.Value * unit.Value, unit.Dimension) { IsNumeric = true };
                    continue;
                }

                _hasOperator = true;
                left = Combine(left, Power(unitAllowed: false, afterSlash: false), divide: false);
            }

            return left;
        }

        private static ScienceValue Combine(ScienceValue left, ScienceValue right, bool divide)
        {
            if (left.IsCelsius || right.IsCelsius)
            {
                throw Celsius();
            }

            if (divide && right.Value == 0)
            {
                throw new ScienceCalculationException(ScienceErrorKind.Undefined, "Division by zero.");
            }

            return new ScienceValue(
                divide ? left.Value / right.Value : left.Value * right.Value,
                divide ? left.Dimension / right.Dimension : left.Dimension * right.Dimension)
            {
                IsNumeric = left.IsNumeric && right.IsNumeric,
            };
        }

        private ScienceValue Signed(bool unitAllowed = false, bool afterSlash = false)
        {
            if (Current is { } sign && (sign.Is('-') || sign.Is('+')))
            {
                _position++;
                ScienceValue value = Signed();
                return sign.Is('+')
                    ? value
                    : value.IsCelsius && value.Literal is { } celsius
                        ? value with { Value = -(value.Value - celsius.UnitOffset) + celsius.UnitOffset }
                        : value with { Value = -value.Value };
            }

            return Power(unitAllowed, afterSlash);
        }

        private ScienceValue Power(bool unitAllowed, bool afterSlash)
        {
            ScienceValue value = Primary(unitAllowed, afterSlash);
            if (Current is not { } op || !op.Is('^'))
            {
                return value;
            }

            _position++;
            _hasOperator = true;
            bool outer = _inExponent;
            _inExponent = true;
            ScienceValue exponent = Signed();
            _inExponent = outer;
            if (!exponent.Dimension.IsNone)
            {
                throw new ScienceCalculationException(ScienceErrorKind.Dimension, "An exponent cannot have a unit.");
            }

            if (value.IsCelsius)
            {
                throw Celsius();
            }

            if (value.Value == 0 && exponent.Value < 0)
            {
                throw new ScienceCalculationException(ScienceErrorKind.Undefined, "Division by zero.");
            }

            return new ScienceValue(Math.Pow(value.Value, exponent.Value), value.Dimension.Pow(exponent.Value))
            {
                IsNumeric = value.IsNumeric && exponent.IsNumeric,
            };
        }

        private ScienceValue Primary(bool unitAllowed, bool afterSlash)
        {
            ScienceToken token = Current ?? throw Syntax("The expression is not complete.");
            if (token.Kind == ScienceTokenKind.Number)
            {
                return Number(token);
            }

            if (token.Is('('))
            {
                _position++;
                bool outer = _inExponent;
                _inExponent = false;
                ScienceValue inner = Sum();
                _inExponent = outer;
                Close();
                return inner with { Literal = null };
            }

            if (token.Kind != ScienceTokenKind.Name)
            {
                throw Syntax($"\"{token.Text}\" was not expected here.");
            }

            if (Functions.Contains(token.Text))
            {
                return Function(token.Text);
            }

            return Name(token, unitAllowed, afterSlash);
        }

        private void Close()
        {
            if (Current is not { } close || !close.Is(')'))
            {
                throw Syntax("A closing bracket is missing.");
            }

            _position++;
        }

        private ScienceValue Number(ScienceToken token)
        {
            _position++;
            _hasNumber = true;
            _fewestDigits = Math.Min(_fewestDigits, token.CertainDigits);
            if (token.AmbiguousNumber)
            {
                _ambiguousNumber ??= token.Text;
            }

            if (Current is { } percent && percent.Is('%'))
            {
                _position++;
                return new ScienceValue(token.Value / 100, ScienceDimension.None)
                {
                    IsNumeric = true,
                    Literal = new ScienceLiteral(token.WrittenDigits, token.CertainDigits, "%", 0.01, 0, HasUnit: true),
                };
            }

            // A power belongs to the number itself: 10^8 m, not 10^(8 m).
            if (!_inExponent && Current is { Kind: ScienceTokenKind.Name } &&
                TryUnitChain(out ScienceValue unit, out string unitText))
            {
                _hasUnit = true;
                double offset = unit.IsCelsius ? 273.15 : 0;
                return new ScienceValue((token.Value * unit.Value) + offset, unit.Dimension)
                {
                    IsNumeric = true,
                    IsCelsius = unit.IsCelsius,
                    Literal = new ScienceLiteral(
                        token.WrittenDigits, token.CertainDigits, unitText, unit.Value, offset, HasUnit: true)
                    {
                        AlternativeScale = token.AlternativeScale,
                        AlternativeDigits = token.AlternativeDigits,
                    },
                };
            }

            return new ScienceValue(token.Value, ScienceDimension.None)
            {
                IsNumeric = true,
                Literal = new ScienceLiteral(token.WrittenDigits, token.CertainDigits, string.Empty, 1, 0, HasUnit: false)
                {
                    AlternativeScale = token.AlternativeScale,
                    AlternativeDigits = token.AlternativeDigits,
                },
            };
        }

        private ScienceValue Name(ScienceToken token, bool unitAllowed, bool afterSlash)
        {
            string key = ScienceText.CanonicalSymbol(token.Text);
            bool isUnit = owner.TryUnit(token.Text, out ScienceUnit unit, out int unitExponent);
            ScienceValue? given = null;
            variables?.TryGetValue(key, out given);
            ScienceConstant? constant = null;
            owner._constants?.TryGetValue(key, out constant);

            if (unitAllowed && afterSlash && isUnit && (given is not null || constant is not null))
            {
                // 5 km / h: hour, or the Planck constant? The report should not guess.
                throw new ScienceCalculationException(
                    ScienceErrorKind.Ambiguous,
                    $"\"{token.Text}\" after a division can be a unit or a quantity. Write the unit without spaces, as in km/h.");
            }

            if (Next is { } next && next.Is('(') && !next.SpaceBefore && given is null && constant is null)
            {
                throw new ScienceCalculationException(ScienceErrorKind.UnknownName, $"\"{token.Text}\" is not a function Folio knows.");
            }

            _position++;
            if (given is not null)
            {
                _used.AddRange(given.Constants);
                _fewestDigits = Math.Min(_fewestDigits, given.FewestDigits);
                _hasUnit |= given.HasUnit || !given.Dimension.IsNone;
                return new ScienceValue(given.Value, given.Dimension);
            }

            if (constant is not null)
            {
                _used.Add(constant);
                _hasUnit |= !constant.Dimension.IsNone;
                return new ScienceValue(constant.SiValue, constant.Dimension);
            }

            if (unitAllowed && isUnit && unit.Offset == 0)
            {
                _hasUnit = true;
                return new ScienceValue(Math.Pow(unit.Factor, unitExponent), unit.Dimension.Pow(unitExponent)) { IsNumeric = true };
            }

            throw new ScienceCalculationException(ScienceErrorKind.UnknownName, $"\"{token.Text}\" has no value here.");
        }

        private ScienceValue Function(string name)
        {
            _position++;
            _hasOperator = true;
            if (Current is not { } open || !open.Is('('))
            {
                throw Syntax($"Write brackets after {name}.");
            }

            _position++;
            int from = _position;
            ScienceValue inner = Sum();
            bool angleUnit = false;
            for (int i = from; i < _position; i++)
            {
                angleUnit |= tokens[i].Kind == ScienceTokenKind.Name &&
                             (tokens[i].Text is "°" or "π" or "pi" ||
                              (owner._units.TryGet(tokens[i].Text, out var u) && u.Symbol is "rad" or "°"));
            }

            Close();
            if (inner.IsCelsius)
            {
                throw Celsius();
            }

            if (name == "sqrt")
            {
                if (inner.Value < 0)
                {
                    throw new ScienceCalculationException(ScienceErrorKind.Undefined, "The square root of a negative number is not real.");
                }

                return new ScienceValue(Math.Sqrt(inner.Value), inner.Dimension.Pow(0.5)) { IsNumeric = inner.IsNumeric };
            }

            if (name == "abs")
            {
                return new ScienceValue(Math.Abs(inner.Value), inner.Dimension) { IsNumeric = inner.IsNumeric };
            }

            if (!inner.Dimension.IsNone)
            {
                throw new ScienceCalculationException(ScienceErrorKind.Dimension, $"{name} needs a number without a unit.");
            }

            if (name is "ln" or "log" or "log10" && inner.Value <= 0)
            {
                throw new ScienceCalculationException(ScienceErrorKind.Undefined, $"{name} needs a number above zero.");
            }

            if (AngleFunctions.Contains(name) && !angleUnit)
            {
                _angleWithoutUnit = true;
            }

            double value = name switch
            {
                "sin" => Math.Sin(inner.Value),
                "cos" => Math.Cos(inner.Value),
                "tan" => Math.Tan(inner.Value),
                "ln" => Math.Log(inner.Value),
                "log" or "log10" => Math.Log10(inner.Value),
                _ => Math.Exp(inner.Value),
            };

            // sin(π) is 1.2e-16 in floating point.
            if (AngleFunctions.Contains(name) && Math.Abs(value) < 1e-15)
            {
                value = 0;
            }

            return new ScienceValue(value, ScienceDimension.None) { IsNumeric = inner.IsNumeric };
        }

        /// <summary>
        /// Reads a unit such as <c>kg·m/s^2</c>, <c>J/(mol K)</c>, or <c>N m</c>. Spaces around * or / end the unit,
        /// so <c>2 kg * 3 m/s^2</c> stays a product of two quantities.
        /// </summary>
        private bool TryUnitChain(out ScienceValue unit, out string text)
        {
            int first = _position;
            int variableLike = 0;
            if (!TryUnitFactor(ref variableLike, out unit))
            {
                text = string.Empty;
                return false;
            }

            int parts = 1;
            bool slash = false;
            while (Current is { } token)
            {
                bool tight = !token.SpaceBefore && Next is { SpaceBefore: false };
                if ((token.Is('/') || token.Is('*')) && tight)
                {
                    int back = _position;
                    bool divide = token.Is('/');
                    _position++;
                    ScienceValue? factor = Current is { } open && open.Is('(') ? UnitGroup() : TryFactor();
                    if (factor is null)
                    {
                        _position = back;
                        break;
                    }

                    unit = Times(unit, factor, divide);
                    slash |= divide;
                    parts++;
                    continue;
                }

                if (token.Kind == ScienceTokenKind.Name && token.SpaceBefore && !ProseUnits.Contains(token.Text) &&
                    variables?.ContainsKey(ScienceText.CanonicalSymbol(token.Text)) != true &&
                    !Functions.Contains(token.Text))
                {
                    if (TryFactor() is not { } factor)
                    {
                        break;
                    }

                    if (slash)
                    {
                        throw new ScienceCalculationException(
                            ScienceErrorKind.Ambiguous,
                            "A unit after a slash is ambiguous. Use brackets, as in J/(kg K).");
                    }

                    unit = Times(unit, factor, divide: false);
                    parts++;
                    continue;
                }

                break;
            }

            if (parts > 1)
            {
                // Inside a compound unit a degree Celsius is an interval, equal to a kelvin.
                unit = unit with { IsCelsius = false };
            }
            else if (variableLike > 0)
            {
                _unitOrValue ??= tokens[first].Text;
            }

            text = UnitText(first, _position);
            return true;

            ScienceValue? TryFactor()
            {
                int ignored = 0;
                return TryUnitFactor(ref ignored, out ScienceValue value) ? value : null;
            }
        }

        private static ScienceValue Times(ScienceValue left, ScienceValue right, bool divide) => new(
            divide ? left.Value / right.Value : left.Value * right.Value,
            divide ? left.Dimension / right.Dimension : left.Dimension * right.Dimension);

        private ScienceValue? UnitGroup()
        {
            int back = _position;
            _position++;
            ScienceValue? total = null;
            bool divide = false;
            while (Current is { } token)
            {
                if (token.Is(')'))
                {
                    _position++;
                    if (total is null)
                    {
                        break;
                    }

                    return total;
                }

                if (total is not null && (token.Is('*') || token.Is('/')))
                {
                    divide = token.Is('/');
                    _position++;
                    continue;
                }

                int ignored = 0;
                if (!TryUnitFactor(ref ignored, out ScienceValue factor))
                {
                    break;
                }

                total = total is null ? factor : Times(total, factor, divide);
                divide = false;
            }

            _position = back;
            return null;
        }

        private bool TryUnitFactor(ref int variableLike, out ScienceValue value)
        {
            value = null!;
            if (Current is not { Kind: ScienceTokenKind.Name } token ||
                !owner.TryUnit(token.Text, out ScienceUnit unit, out int exponent))
            {
                return false;
            }

            if (variables?.ContainsKey(ScienceText.CanonicalSymbol(token.Text)) == true)
            {
                variableLike++;
            }

            _position++;
            double power = exponent;
            if (Current is { } caret && caret.Is('^'))
            {
                int back = _position;
                _position++;
                bool bracket = Current is { } open && open.Is('(');
                if (bracket)
                {
                    _position++;
                }

                double sign = 1;
                if (Current is { } minus && (minus.Is('-') || minus.Is('+')))
                {
                    sign = minus.Is('-') ? -1 : 1;
                    _position++;
                }

                if (Current is { Kind: ScienceTokenKind.Number } number)
                {
                    power = sign * number.Value;
                    _position++;
                    if (bracket)
                    {
                        Close();
                    }
                }
                else
                {
                    _position = back;
                }
            }

            value = new ScienceValue(Math.Pow(unit.Factor, power), unit.Dimension.Pow(power))
            {
                IsCelsius = unit.Offset != 0 && power == 1,
            };
            return true;
        }

        private string UnitText(int from, int to)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < to; i++)
            {
                if (i > from && tokens[i].SpaceBefore && !tokens[i].Is(')') && !tokens[i - 1].Is('('))
                {
                    sb.Append(' ');
                }

                sb.Append(tokens[i].Text);
            }

            return sb.Replace("^(2)", "^2").Replace("^(3)", "^3").Replace("^(4)", "^4").Replace("^(-1)", "^-1")
                .Replace("^(-2)", "^-2").Replace("^(-3)", "^-3").ToString();
        }

        private static string Kind(ScienceValue value) =>
            value.Dimension.IsNone ? "a plain number" : "a quantity in " + value.Dimension;

        private static ScienceCalculationException Celsius() => new(
            ScienceErrorKind.Ambiguous, "Folio does not calculate with °C. Use kelvin.");

        private static ScienceCalculationException Syntax(string message) => new(ScienceErrorKind.Syntax, message);
    }
}
