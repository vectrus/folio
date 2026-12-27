using System.Text;
using System.Text.RegularExpressions;

namespace Folio.App.Science;

/// <summary>Text that remembers where each character came from, so a report can quote the original.</summary>
internal sealed class MappedText
{
    private readonly int[] _map;

    public MappedText(string text)
        : this(text, Enumerable.Range(0, text.Length + 1).ToArray())
    {
    }

    private MappedText(string text, int[] map)
    {
        Text = text;
        _map = map;
    }

    public string Text { get; }

    public int SourceIndex(int index) => _map[Math.Clamp(index, 0, _map.Length - 1)];

    public MappedText Replace(Regex regex, Func<Match, string> replacement)
    {
        Match match = regex.Match(Text);
        if (!match.Success)
        {
            return this;
        }

        var sb = new StringBuilder(Text.Length);
        var map = new List<int>(Text.Length + 1);
        int position = 0;
        while (match.Success)
        {
            Copy(position, match.Index);
            string value = replacement(match);
            for (int i = 0; i < value.Length; i++)
            {
                // Spread the replacement over the replaced characters.
                map.Add(_map[match.Index + Math.Min(i, Math.Max(0, match.Length - 1))]);
            }

            sb.Append(value);
            position = match.Index + match.Length;
            match = match.NextMatch();
        }

        Copy(position, Text.Length);
        map.Add(_map[^1]);
        return new MappedText(sb.ToString(), map.ToArray());

        void Copy(int from, int to)
        {
            sb.Append(Text, from, to - from);
            for (int i = from; i < to; i++)
            {
                map.Add(_map[i]);
            }
        }
    }
}

/// <summary>Turns Markdown, LaTeX, and Unicode spellings of mathematics into one plain notation.</summary>
internal static partial class ScienceText
{
    private const RegexOptions Options = RegexOptions.CultureInvariant;

    private const string Superscripts = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻ⁿ";
    private const string SuperscriptPlain = "0123456789+-n";
    private const string Subscripts = "₀₁₂₃₄₅₆₇₈₉";

    [GeneratedRegex(@"^[ \t]*(```|~~~)[\s\S]*?^[ \t]*\1[^\n]*$", Options | RegexOptions.Multiline)]
    private static partial Regex CodeFence { get; }
    [GeneratedRegex(@"\]\([^)\s]*\)|https?://\S+", Options)]
    private static partial Regex Link { get; }
    [GeneratedRegex(@"^[ \t]*(?:>[ \t]*)*(?:[-*+]|\d{1,3}[.)])[ \t]+", Options | RegexOptions.Multiline)]
    private static partial Regex ListMarker { get; }
    [GeneratedRegex(@"^[ \t]*(?:>[ \t]*)+", Options | RegexOptions.Multiline)]
    private static partial Regex QuoteMarker { get; }
    [GeneratedRegex(@"\\[dt]?frac\s*\{([^{}]*)\}\s*\{([^{}]*)\}", Options)]
    private static partial Regex Frac { get; }
    [GeneratedRegex(@"\\sqrt\s*\{([^{}]*)\}", Options)]
    private static partial Regex LatexSqrt { get; }
    [GeneratedRegex(@"\\(?:mathrm|text|textrm|mathbf|mathit|operatorname)\s*\{([^{}]*)\}", Options)]
    private static partial Regex LatexText { get; }
    [GeneratedRegex(@"\\(?:left|right|big|Big|displaystyle)(?![A-Za-z])", Options)]
    private static partial Regex LatexSize { get; }
    [GeneratedRegex(@"\\[,;:!]", Options)]
    private static partial Regex LatexSpace { get; }
    [GeneratedRegex(@"\\([A-Za-z]+)", Options)]
    private static partial Regex LatexWord { get; }
    [GeneratedRegex(@"\*\*(?=\S)(?!\d)|(?<=\S)(?<!\d)\*\*|(?<![\w*])\*\*(?=\d)|(?<=\d)\*\*(?![\w*(])|__|`|\$", Options)]
    private static partial Regex Emphasis { get; }
    [GeneratedRegex(@"(?<![\w*)\]])\*(?=[^\s*])([^*\n]{1,40}?)(?<=[^\s*])\*(?![\w*(])", Options)]
    private static partial Regex Italic { get; }
    [GeneratedRegex(@"(?<=[\w)])\*\*(?=[\w(\-])", Options)]
    private static partial Regex PythonPower { get; }
    [GeneratedRegex("[" + Superscripts + "]+", Options)]
    private static partial Regex Superscript { get; }
    [GeneratedRegex("_?[" + Subscripts + "]+", Options)]
    private static partial Regex Subscript { get; }
    [GeneratedRegex(@"_\{([^{}\s]{1,12})\}", Options)]
    private static partial Regex SubscriptBraces { get; }
    [GeneratedRegex(@"[×⋅·∙•−–µℏ½¼¾√\{\}]", Options)]
    private static partial Regex Characters { get; }
    [GeneratedRegex(@" sqrt[ ]*(\d+(?:\.\d+)?|\p{L}\w*)(?![\w(])", Options)]
    private static partial Regex BareRoot { get; }
    [GeneratedRegex(@"(?<=\d)\s*x\s*(?=10\s*\^)|(?<=[\w)]\s)x(?=\s+[\d(])", Options)]
    private static partial Regex TimesLetter { get; }
    [GeneratedRegex(@"°\s+C\b|\^\s*\(?\s*\\?circ\s*\)?\s*C\b", Options)]
    private static partial Regex DegreeCelsius { get; }
    [GeneratedRegex(@"\^\s*\(\s*circ\s*\)|\^\s*circ\b", Options)]
    private static partial Regex DegreeLatex { get; }
    [GeneratedRegex(@"(?<=[\p{L}\d²³])\s+per\s+(?=\p{L})", Options)]
    private static partial Regex Per { get; }

    private static readonly Dictionary<string, string> LatexWords = new(StringComparer.Ordinal)
    {
        ["times"] = "*", ["cdot"] = "*", ["div"] = "/", ["pm"] = "±", ["approx"] = "≈", ["simeq"] = "≈", ["sim"] = "~",
        ["neq"] = "≠", ["ne"] = "≠", ["leq"] = "≤", ["geq"] = "≥", ["le"] = "≤", ["ge"] = "≥", ["int"] = "∫", ["infty"] = "∞",
        ["quad"] = " ", ["qquad"] = " ", ["degree"] = "°", ["circ"] = "circ",
        ["hbar"] = "ħ", ["pi"] = "π", ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["Delta"] = "Δ", ["delta"] = "δ",
        ["epsilon"] = "ε", ["varepsilon"] = "ε", ["theta"] = "θ", ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["rho"] = "ρ",
        ["sigma"] = "σ", ["tau"] = "τ", ["phi"] = "φ", ["varphi"] = "φ", ["Phi"] = "Φ", ["omega"] = "ω", ["Omega"] = "Ω",
        ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan", ["ln"] = "ln", ["log"] = "log", ["exp"] = "exp",
    };

    /// <summary>Greek letters written as words, so <c>lambda</c> and <c>λ</c> match.</summary>
    private static readonly Dictionary<string, string> GreekWords = new(StringComparer.Ordinal)
    {
        ["hbar"] = "ħ", ["pi"] = "π", ["alpha"] = "α", ["gamma"] = "γ", ["epsilon"] = "ε", ["eps"] = "ε", ["theta"] = "θ",
        ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["rho"] = "ρ", ["sigma"] = "σ", ["tau"] = "τ", ["phi"] = "φ",
        ["omega"] = "ω", ["Phi"] = "Φ",
    };

    /// <summary>Full normalization of a document or selection. Line breaks stay.</summary>
    public static MappedText NormalizeDocument(string text)
    {
        var mapped = new MappedText(text).Replace(CodeFence, m => "\n");
        string lines = mapped.Text;
        mapped = mapped
            .Replace(LineBreak, m => JoinsLines(lines, m.Index, m.Index + m.Length) ? " " : "\n")
            .Replace(Link, m => m.Value[0] == ']' ? "] " : " ")
            .Replace(ListMarker, m => new string(' ', m.Length))
            .Replace(QuoteMarker, m => new string(' ', m.Length));
        return NormalizeMath(mapped);
    }

    [GeneratedRegex(@"\r\n|\n|\r", Options)]
    private static partial Regex LineBreak { get; }

    /// <summary>
    /// A hard-wrapped sentence continues on the next line. Equations, lists, tables, and headings do not.
    /// </summary>
    private static bool JoinsLines(string text, int end, int next)
    {
        int start = end == 0 ? 0 : text.LastIndexOfAny(['\r', '\n'], end - 1) + 1;
        int stop = text.IndexOfAny(['\r', '\n'], next);
        ReadOnlySpan<char> before = text.AsSpan(start, end - start).Trim();
        ReadOnlySpan<char> after = text.AsSpan(next, (stop < 0 ? text.Length : stop) - next).Trim();
        if (before.IsEmpty || after.IsEmpty || before[0] is '#' or '|' || after[0] is '#' or '|' or '>' or '-' or '*' or '+' or '$')
        {
            return false;
        }

        if (before.IndexOfAny('=', '≈') >= 0 || after.IndexOfAny('=', '≈') >= 0 || before[^1] is '.' or ':' or ';' or '!' or '?')
        {
            return false;
        }

        // "1. first item"
        int digits = 0;
        while (digits < after.Length && char.IsAsciiDigit(after[digits]))
        {
            digits++;
        }

        return digits == 0 || digits > 3 || digits + 1 >= after.Length || after[digits] is not ('.' or ')') || after[digits + 1] != ' ';
    }

    public static string NormalizeExpression(string text) => NormalizeMath(new MappedText(text)).Text;

    private static MappedText NormalizeMath(MappedText text)
    {
        text = text
            .Replace(LatexText, m => " " + m.Groups[1].Value)
            .Replace(LatexSize, _ => string.Empty)
            .Replace(LatexSpace, _ => "\u2009");
        for (int i = 0; i < 3; i++)
        {
            // Innermost first, so a fraction inside a root is handled as well.
            text = text
                .Replace(Frac, m => $"(({m.Groups[1].Value})/({m.Groups[2].Value}))")
                .Replace(LatexSqrt, m => $"sqrt({m.Groups[1].Value})");
        }

        return text
            .Replace(LatexWord, m => LatexWords.TryGetValue(m.Groups[1].Value, out string? word) ? word : m.Groups[1].Value)
            .Replace(Italic, m => " " + m.Groups[1].Value + " ")
            .Replace(PythonPower, _ => "^")
            .Replace(Emphasis, _ => " ")
            .Replace(Superscript, m => "^(" + string.Concat(m.Value.Select(c => SuperscriptPlain[Superscripts.IndexOf(c)])) + ")")
            .Replace(Subscript, m => "_" + string.Concat(m.Value.TrimStart('_').Select(c => (char)('0' + Subscripts.IndexOf(c)))))
            .Replace(SubscriptBraces, m => "_" + m.Groups[1].Value)
            .Replace(DegreeCelsius, _ => "°C")
            .Replace(DegreeLatex, _ => "°")
            .Replace(Characters, m => m.Value[0] switch
            {
                '−' or '–' => "-",
                'µ' => "μ",
                'ℏ' => "ħ",
                '½' => "(1/2)",
                '¼' => "(1/4)",
                '¾' => "(3/4)",
                '√' => " sqrt",
                '{' => "(",
                '}' => ")",
                _ => "*",
            })
            .Replace(BareRoot, m => " sqrt(" + m.Groups[1].Value + ")")
            .Replace(TimesLetter, _ => "*")
            .Replace(Per, _ => "/");
    }

    /// <summary>One spelling for a symbol: Greek letters, no underscore. <c>mu_0</c> and <c>μ0</c> become the same.</summary>
    public static string CanonicalSymbol(string symbol)
    {
        string text = symbol.Trim();
        int underscore = text.IndexOf('_');
        string head = underscore < 0 ? text : text[..underscore];
        string tail = underscore < 0 ? string.Empty : text[(underscore + 1)..];
        if (underscore < 0)
        {
            // "mu0" has its index attached without an underscore.
            int end = head.Length;
            while (end > 0 && char.IsAsciiDigit(head[end - 1]))
            {
                end--;
            }

            (head, tail) = (head[..end], head[end..]);
        }

        if (GreekWords.TryGetValue(head, out string? greek))
        {
            head = greek;
        }

        return (head + tail).Replace("_", string.Empty).Replace('ϕ', 'φ').Replace('ϵ', 'ε').Replace('∆', 'Δ');
    }

    [GeneratedRegex(@"[\p{L}][\p{L}\d_]*", Options)]
    private static partial Regex Words { get; }
    [GeneratedRegex(@"\^\((-?\w+)\)", Options)]
    private static partial Regex SimplePowerBrackets { get; }
    [GeneratedRegex(@"(?<![\p{L}\d_)^/])\(([\w^]+)\)|(?<=/)\((\d+|\p{L}\d*(?:\^\d)?)\)", Options)]
    private static partial Regex SimpleBrackets { get; }
    [GeneratedRegex(@"\((\d/\d)\)", Options)]
    private static partial Regex HalfBrackets { get; }
    [GeneratedRegex(@"(?<=^|=)\(([^()=]+)\)(?=$|=)", Options)]
    private static partial Regex OuterBrackets { get; }

    /// <summary>Formula text without spaces, dots, or optional brackets, for exact comparison.</summary>
    public static string CanonicalFormula(string text)
    {
        string plain = Words.Replace(NormalizeExpression(text), m => CanonicalSymbol(m.Value));
        var sb = new StringBuilder(plain.Length);
        foreach (char c in plain)
        {
            if (!char.IsWhiteSpace(c) && c is not '*')
            {
                sb.Append(c);
            }
        }

        // LaTeX fractions arrive as ((a)/(b)); drop the brackets that change nothing.
        string compact = SimplePowerBrackets.Replace(sb.ToString(), "^$1");
        compact = SimpleBrackets.Replace(compact, "$1$2");
        compact = HalfBrackets.Replace(compact, "$1");
        return OuterBrackets.Replace(compact, "$1");
    }
}
