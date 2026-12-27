using System.Text.RegularExpressions;

namespace Folio.App.Science;

/// <summary>Part of a segment, as token positions. End is exclusive.</summary>
internal readonly record struct ScienceSpan(int From, int To)
{
    public bool IsEmpty => To <= From;
}

internal enum ScienceClaimKind
{
    /// <summary>A named constant with a value: "the speed of light is 3e8 m/s".</summary>
    Constant,

    /// <summary>Two or more sides joined by an equals sign.</summary>
    Equation,

    /// <summary>Two sides joined by a word such as "is". Only a clear calculation or conversion counts.</summary>
    Spoken,
}

internal sealed record ScienceFormMatch(ScienceFormula Formula, ScienceForm Form, int Side, ScienceSpan Whole);

internal sealed class ScienceClaim
{
    public required ScienceClaimKind Kind { get; init; }
    public ScienceConstant? Constant { get; init; }

    /// <summary>The claim in the segment, including the name of a constant.</summary>
    public required ScienceSpan Whole { get; init; }

    public List<ScienceSpan> Sides { get; } = [];

    /// <summary>For each side: written with ≈ or "about".</summary>
    public List<bool> Approximate { get; } = [];

    public List<ScienceFormMatch> Forms { get; } = [];
}

/// <summary>A sentence, list item, or table row.</summary>
internal sealed class ScienceSegment
{
    public required int Start { get; init; }
    public required int End { get; init; }
    public bool IsHeading { get; init; }
    public List<ScienceToken> Tokens { get; init; } = [];
    public List<ScienceClaim> Claims { get; } = [];
    public List<ScienceConstant> Mentions { get; } = [];
}

/// <summary>
/// Finds claims in Markdown or plain text with fixed rules. It decides what a claim is; it does not judge it.
/// </summary>
internal sealed partial class ScienceClaimExtractor
{
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "approx", "ca", "bijv", "bv", "fig", "eq", "vgl", "nr", "no", "vs", "dr", "prof", "ir", "ing", "mr", "mrs",
        "st", "resp", "incl", "excl", "ong", "cf", "al", "ref", "sec", "vol", "pp",
    };

    /// <summary>Short words that look like symbols.</summary>
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "in", "is", "of", "to", "at", "so", "by", "if", "or", "on", "as", "am", "an", "we", "it", "be", "he", "and", "the", "for",
        "was", "are", "has", "had", "but", "not", "per", "via", "its", "our", "one", "two", "all", "any", "can", "now", "let", "say",
        "use", "get", "you", "how", "why", "who", "van", "een", "het", "de", "en", "te", "op", "om", "ik", "je", "ze", "zo", "er",
        "als", "dus", "dan", "met", "bij", "uit", "ook", "tot", "die", "dat", "wat", "dit", "wel", "nog", "nu", "na", "al", "aan",
        "want", "with", "from", "that", "then", "this", "when", "than", "also", "only", "over", "voor", "naar", "door",
    };

    private static readonly HashSet<string> ApproximateWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "approximately", "roughly", "around", "nearly", "almost", "approx", "circa", "ca", "ongeveer", "bijna", "rond", "zo'n",
    };

    private static readonly HashSet<string> ExactWords = new(StringComparer.OrdinalIgnoreCase) { "exactly", "precisely", "precies", "exact" };

    private static readonly HashSet<string> SpokenEquals = new(StringComparer.OrdinalIgnoreCase)
    {
        "is", "equals", "gives", "makes", "bedraagt", "geeft",
    };

    /// <summary>Words that say a value follows, so "Pi 4" and "Pi (2012)" are not values of π.</summary>
    private static readonly HashSet<string> StrongConnectors = new(StringComparer.OrdinalIgnoreCase)
    {
        "is", "was", "equals", "equal", "bedraagt", "gelijk", "value", "waarde",
    };

    private static readonly HashSet<string> Connectors = new(StringComparer.OrdinalIgnoreCase)
    {
        "of", "in", "a", "an", "the", "to", "has", "have", "are", "at", "on", "vacuum", "vacuüm", "earth", "surface", "sea", "level",
        "van", "de", "het", "een", "heeft", "aan", "op", "aarde", "aardoppervlak", "constant", "constante", "itself", "zelf",
        "defined", "as", "exactly", "precies", "precisely", "ook", "also", "symbol", "symbool",
    };

    private static readonly HashSet<string> Multiples = new(StringComparer.OrdinalIgnoreCase)
    {
        "half", "twice", "double", "triple", "times", "percent", "tenth", "third", "quarter", "fraction", "multiple",
        "helft", "dubbele", "keer", "maal", "procent", "tiende", "derde", "kwart", "than", "dan", "below", "above", "onder", "boven",
    };

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s", RegexOptions.CultureInvariant)]
    private static partial Regex Heading { get; }

    private readonly ScienceCatalog _catalog;
    private readonly ScienceExpressionParser _parser;
    private readonly Dictionary<string, List<(string[] Words, ScienceConstant Constant)>> _names = new(StringComparer.OrdinalIgnoreCase);

    public ScienceClaimExtractor(ScienceCatalog catalog, ScienceExpressionParser parser)
    {
        _catalog = catalog;
        _parser = parser;
        foreach (var constant in catalog.Constants)
        {
            foreach (string name in constant.Aliases.Prepend(constant.Name))
            {
                string plain = ScienceText.NormalizeExpression(name);
                string[] words = ScienceExpressionParser.Tokenize(plain, 0, plain.Length).Select(t => t.Text).ToArray();
                if (!_names.TryGetValue(words[0], out var list))
                {
                    _names[words[0]] = list = [];
                }

                list.Add((words, constant));
            }
        }

        foreach (var list in _names.Values)
        {
            list.Sort((a, b) => b.Words.Length.CompareTo(a.Words.Length));
        }
    }

    public static bool IsStopWord(string word) => StopWords.Contains(word);

    public IEnumerable<ScienceSegment> Extract(string text)
    {
        int lineStart = 0;
        while (lineStart <= text.Length)
        {
            int lineEnd = text.IndexOf('\n', lineStart);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }

            if (Heading.IsMatch(text[lineStart..Math.Min(lineEnd, lineStart + 12)]))
            {
                yield return new ScienceSegment { Start = lineStart, End = lineEnd, IsHeading = true };
            }
            else
            {
                foreach (var (start, end) in Sentences(text, lineStart, lineEnd))
                {
                    yield return Read(text, start, end);
                }
            }

            lineStart = lineEnd + 1;
        }
    }

    private static IEnumerable<(int Start, int End)> Sentences(string text, int start, int end)
    {
        int from = start;
        for (int i = start; i < end; i++)
        {
            char c = text[i];
            if (c is not ('.' or '!' or '?' or ';') || (i + 1 < end && !char.IsWhiteSpace(text[i + 1]) && text[i + 1] is not (')' or '"' or '”')))
            {
                continue;
            }

            if (c == '!' && text.AsSpan(i + 1, end - i - 1).TrimStart() is ['=', ..])
            {
                // 5! = 120
                continue;
            }

            if (c == '.')
            {
                int word = i;
                while (word > from && char.IsLetter(text[word - 1]))
                {
                    word--;
                }

                bool dotted = i > from && (text[i - 1] == '.' || (i - word == 1 && word > from && text[word - 1] == '.'));
                bool more = i + 1 < end;
                if (more && (dotted || Abbreviations.Contains(text[word..i])))
                {
                    continue;
                }
            }

            yield return (from, i);
            from = i + 1;
        }

        if (from < end)
        {
            yield return (from, end);
        }
    }

    private ScienceSegment Read(string text, int start, int end)
    {
        List<ScienceToken> tokens = ScienceExpressionParser.Tokenize(text, start, end);
        var segment = new ScienceSegment { Start = start, End = end, Tokens = tokens };
        if (tokens.Count == 0)
        {
            return segment;
        }

        var taken = new bool[tokens.Count];
        FindNamedConstants(segment, taken);
        FindEquations(text, segment, taken);
        FindSpokenEquations(segment, taken);
        return segment;
    }

    private void FindNamedConstants(ScienceSegment segment, bool[] taken)
    {
        List<ScienceToken> tokens = segment.Tokens;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != ScienceTokenKind.Name || !_names.TryGetValue(tokens[i].Text, out var names))
            {
                continue;
            }

            foreach (var (words, constant) in names)
            {
                if (!Matches(tokens, i, words))
                {
                    continue;
                }

                bool isLetter = constant.Dimension.IsNone && words is [{ Length: <= 2 }];
                if (!isLetter)
                {
                    segment.Mentions.Add(constant);
                }

                int after = i + words.Length;
                if (!FollowsMultiple(tokens, i) && ReadConstantValue(tokens, i, after, constant) is { } claim)
                {
                    segment.Claims.Add(claim);
                    for (int t = claim.Whole.From; t < claim.Whole.To; t++)
                    {
                        taken[t] = true;
                    }
                }

                i = after - 1;
                break;
            }
        }
    }

    private static bool Matches(List<ScienceToken> tokens, int at, string[] words)
    {
        if (at + words.Length > tokens.Count)
        {
            return false;
        }

        for (int i = 0; i < words.Length; i++)
        {
            string token = tokens[at + i].Text;
            if (!string.Equals(token == "’" ? "'" : token, words[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool FollowsMultiple(List<ScienceToken> tokens, int at)
    {
        if (at > 0 && tokens[at - 1].Kind == ScienceTokenKind.Operator && !tokens[at - 1].Is('('))
        {
            return true;
        }

        for (int i = Math.Max(0, at - 4); i < at; i++)
        {
            if (Multiples.Contains(tokens[i].Text) || tokens[i].Is('%'))
            {
                return true;
            }
        }

        return false;
    }

    private ScienceClaim? ReadConstantValue(List<ScienceToken> tokens, int from, int after, ScienceConstant constant)
    {
        bool approximate = false;
        bool connected = false;
        bool strong = false;
        for (int i = after; i < tokens.Count && i < after + 12; i++)
        {
            ScienceToken token = tokens[i];
            bool negative = token.Is('-') && i + 1 < tokens.Count && tokens[i + 1].Kind == ScienceTokenKind.Number;
            if (token.Kind == ScienceTokenKind.Number || negative)
            {
                if (!connected || (constant.Dimension.IsNone && !strong))
                {
                    return null;
                }

                ScienceSpan value = WalkRight(tokens, i, tokens.Count);
                if (value.IsEmpty || !EndsCleanly(tokens, value.To) ||
                    (value.To < tokens.Count && Multiples.Contains(tokens[value.To].Text)))
                {
                    return null;
                }

                var claim = new ScienceClaim
                {
                    Kind = ScienceClaimKind.Constant,
                    Constant = constant,
                    Whole = new ScienceSpan(from, value.To),
                };
                claim.Sides.Add(value);
                claim.Approximate.Add(approximate);
                return claim;
            }

            if (token.Kind == ScienceTokenKind.Equals)
            {
                approximate |= token.Approximate;
                connected = strong = true;
            }
            else if (ApproximateWords.Contains(token.Text) || token.Text == "~")
            {
                approximate = connected = strong = true;
            }
            else if (StrongConnectors.Contains(token.Text))
            {
                connected = strong = true;
            }
            else if (token.Text is "|" or ":")
            {
                connected = strong = true;
            }
            else if (token.Text is "," or "." or "(" or ")" || Connectors.Contains(token.Text))
            {
                connected = true;
            }
            else if (token.Kind != ScienceTokenKind.Name ||
                     !constant.Symbols.Any(s => ScienceText.CanonicalSymbol(s) == ScienceText.CanonicalSymbol(token.Text)))
            {
                return null;
            }
        }

        return null;
    }

    private void FindEquations(string text, ScienceSegment segment, bool[] taken)
    {
        List<ScienceToken> tokens = segment.Tokens;
        ScienceClaim? chain = null;
        int chainEnd = -1;
        for (int i = 0; i < tokens.Count; i++)
        {
            bool relation = tokens[i].Text is "≥" or "≤";
            if ((tokens[i].Kind != ScienceTokenKind.Equals && !relation) || taken[i])
            {
                continue;
            }

            int previous = PreviousEquals(tokens, i);
            int next = NextEquals(tokens, i);
            ScienceFormMatch? form = FindForm(text, tokens, i, previous, next);
            if (relation && form is null)
            {
                continue;
            }

            bool approximate = tokens[i].Approximate;
            int rightStart = SkipApproximation(tokens, i + 1, ref approximate);
            ScienceSpan left = form is null ? WalkLeft(tokens, i, previous + 1) : SplitForm(form, i).Left;
            ScienceSpan right = form is null ? WalkRight(tokens, rightStart, next) : SplitForm(form, i).Right;

            // a = b = c is one chain only when b fills the space between both signs.
            bool continues = chain is not null && chainEnd == i && left.From <= chain.Sides[^1].From;
            if (!continues)
            {
                chain = new ScienceClaim { Kind = ScienceClaimKind.Equation, Whole = new ScienceSpan(left.From, right.To) };
                chain.Sides.Add(left);
                chain.Approximate.Add(false);
                segment.Claims.Add(chain);
            }

            chain!.Sides.Add(right);
            chain.Approximate.Add(approximate);
            if (form is not null)
            {
                chain.Forms.Add(form with { Side = chain.Sides.Count - 2 });
            }

            chainEnd = right.To;
        }

        static (ScienceSpan Left, ScienceSpan Right) SplitForm(ScienceFormMatch form, int equals) =>
            (new ScienceSpan(form.Whole.From, equals), new ScienceSpan(equals + 1, form.Whole.To));
    }

    private void FindSpokenEquations(ScienceSegment segment, bool[] taken)
    {
        List<ScienceToken> tokens = segment.Tokens;
        for (int i = 1; i < tokens.Count - 1; i++)
        {
            if (taken[i] || tokens[i].Kind != ScienceTokenKind.Name || !SpokenEquals.Contains(tokens[i].Text))
            {
                continue;
            }

            bool approximate = false;
            int start = SkipApproximation(tokens, i + 1, ref approximate);
            ScienceSpan left = WalkLeft(tokens, i, PreviousEquals(tokens, i) + 1);
            ScienceSpan right = WalkRight(tokens, start, NextEquals(tokens, i));
            if (left.IsEmpty || right.IsEmpty || !HasNumber(tokens, left) || !HasNumber(tokens, right) || !EndsClause(tokens, right.To))
            {
                continue;
            }

            var claim = new ScienceClaim { Kind = ScienceClaimKind.Spoken, Whole = new ScienceSpan(left.From, right.To) };
            claim.Sides.Add(left);
            claim.Sides.Add(right);
            claim.Approximate.Add(false);
            claim.Approximate.Add(approximate);
            segment.Claims.Add(claim);
        }
    }

    private static bool HasNumber(List<ScienceToken> tokens, ScienceSpan span)
    {
        for (int i = span.From; i < span.To; i++)
        {
            if (tokens[i].Kind == ScienceTokenKind.Number)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>"5 km is 3 miles shorter" is not a conversion, so the value must close its clause.</summary>
    private static bool EndsClause(List<ScienceToken> tokens, int at) =>
        at >= tokens.Count ||
        (tokens[at].Kind == ScienceTokenKind.Other && tokens[at].Text is "," or ":" or "|" or "\"" or "”") ||
        tokens[at].Is(')') ||
        tokens[at].Text.ToLowerInvariant() is "and" or "or" or "so" or "which" or "because" or "but" or "en" or "of" or "dus" or "want" or "maar";

    private static int PreviousEquals(List<ScienceToken> tokens, int at)
    {
        for (int i = at - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == ScienceTokenKind.Equals)
            {
                return i;
            }
        }

        return -1;
    }

    private static int NextEquals(List<ScienceToken> tokens, int at)
    {
        for (int i = at + 1; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == ScienceTokenKind.Equals)
            {
                return i;
            }
        }

        return tokens.Count;
    }

    private static int SkipApproximation(List<ScienceToken> tokens, int at, ref bool approximate)
    {
        while (at < tokens.Count)
        {
            string text = tokens[at].Text;
            if (ApproximateWords.Contains(text) || text == "~")
            {
                approximate = true;
            }
            else if (!ExactWords.Contains(text) && !(text == "." && at > 0 && ApproximateWords.Contains(tokens[at - 1].Text)))
            {
                break;
            }

            at++;
        }

        return at;
    }

    private bool IsProse(List<ScienceToken> tokens, int i)
    {
        ScienceToken token = tokens[i];
        if (token.Kind != ScienceTokenKind.Name)
        {
            return false;
        }

        if (StopWords.Contains(token.Text))
        {
            return true;
        }

        if (i + 1 < tokens.Count && tokens[i + 1].Is('(') && !tokens[i + 1].SpaceBefore)
        {
            // A function, also when Folio does not know it: arcsin(0.5)
            return false;
        }

        if (token.Text is "a" or "A" or "I" && i + 1 < tokens.Count && tokens[i + 1] is { Kind: ScienceTokenKind.Name, SpaceBefore: true } next)
        {
            // "a day", "a force", "I think"
            return next.Text.Length > 2 && next.Text.All(char.IsLetter) && !ScienceExpressionParser.IsFunction(next.Text);
        }

        return token.Text.Length >= 4 &&
               !token.Text.Contains('_') &&
               !ScienceExpressionParser.IsFunction(token.Text) &&
               !_parser.IsUnit(token.Text);
    }

    private bool IsMath(List<ScienceToken> tokens, int i) =>
        tokens[i].Kind is ScienceTokenKind.Number or ScienceTokenKind.Operator ||
        (tokens[i].Kind == ScienceTokenKind.Name && !IsProse(tokens, i));

    private bool IsUnitOfNumber(List<ScienceToken> tokens, int i, int from)
    {
        if (tokens[i].Kind != ScienceTokenKind.Name || !_parser.IsUnit(tokens[i].Text))
        {
            return false;
        }

        while (i > from && (tokens[i].Kind == ScienceTokenKind.Name || tokens[i].Is('/') || tokens[i].Is('*') || tokens[i].Is('^')))
        {
            i--;
        }

        return tokens[i].Kind == ScienceTokenKind.Number;
    }

    internal ScienceSpan WalkRight(List<ScienceToken> tokens, int start, int limit)
    {
        int depth = 0;
        int i = start;
        int open = -1;
        for (; i < limit && IsMath(tokens, i); i++)
        {
            ScienceToken token = tokens[i];
            if (token.Is('('))
            {
                if (depth++ == 0)
                {
                    open = i;
                }
            }
            else if (token.Is(')') && --depth < 0)
            {
                break;
            }
            else if (depth == 0 && i > start && i + 1 == limit && limit < tokens.Count && token.Kind == ScienceTokenKind.Name &&
                     token.SpaceBefore && !_parser.IsUnit(token.Text) && EndsQuantity(tokens, i - 1, start))
            {
                // "m = 2 kg v = 3 m/s": v starts the next equation.
                break;
            }
        }

        if (depth > 0)
        {
            // "6 N (the net force)": the bracket is a remark.
            i = open;
        }

        while (i > start && tokens[i - 1].Is('-') && (i >= tokens.Count || tokens[i - 1].SpaceBefore))
        {
            i--;
        }

        return new ScienceSpan(start, i);
    }

    private bool EndsQuantity(List<ScienceToken> tokens, int i, int from)
    {
        // Step back over an exponent: 3 m/s^2, 3 m/s^(2)
        while (i > from && (tokens[i].Is(')') || tokens[i].Is('(') || tokens[i].Is('^') || tokens[i].Kind == ScienceTokenKind.Number))
        {
            i--;
        }

        return IsUnitOfNumber(tokens, i, from);
    }

    internal ScienceSpan WalkLeft(List<ScienceToken> tokens, int end, int limit)
    {
        int depth = 0;
        int i = end - 1;
        int close = -1;
        for (; i >= limit && IsMath(tokens, i); i--)
        {
            ScienceToken token = tokens[i];
            if (token.Is(')'))
            {
                if (depth++ == 0)
                {
                    close = i;
                }
            }
            else if (token.Is('(') && --depth < 0)
            {
                break;
            }
            else if (i == end - 2 && tokens[end - 1] is { Kind: ScienceTokenKind.Name, SpaceBefore: true } &&
                     !_parser.IsUnit(tokens[end - 1].Text) && EndsQuantity(tokens, i, limit))
            {
                break;
            }
            else if (token.Kind == ScienceTokenKind.Number && token.Value is >= 1000 and <= 2100 && i > 0 && i + 1 < end &&
                     tokens[i + 1].Kind == ScienceTokenKind.Name && tokens[i - 1].Kind == ScienceTokenKind.Name && IsProse(tokens, i - 1))
            {
                // "In 1905 E = ..."
                break;
            }
        }

        i = depth > 0 ? close + 1 : i + 1;
        while (i < end && tokens[i].Is('-') && i > 0 && i + 1 < end && tokens[i + 1].SpaceBefore)
        {
            i++;
        }

        // "The sum 1 + 2 + 3 = 6": a short word before the first number.
        while (i + 1 < end && tokens[i].Kind == ScienceTokenKind.Name && tokens[i].Text.Length >= 3 && tokens[i].Text.All(char.IsLower) &&
               !ScienceExpressionParser.IsFunction(tokens[i].Text) && !_parser.IsUnit(tokens[i].Text) &&
               tokens[i + 1] is { Kind: ScienceTokenKind.Number, SpaceBefore: true })
        {
            i++;
        }

        return new ScienceSpan(i, end);
    }

    /// <summary>False when a value stops halfway a calculation.</summary>
    internal static bool EndsCleanly(List<ScienceToken> tokens, int at)
    {
        if (at >= tokens.Count)
        {
            return true;
        }

        ScienceToken next = tokens[at];
        if (next.Is('('))
        {
            return next.SpaceBefore;
        }

        // A dash before a remark is fine: "6 N - the net force".
        return next.Kind != ScienceTokenKind.Operator || next.Is(')') || (next.Is('-') && next.SpaceBefore);
    }

    internal static bool StartsCleanly(List<ScienceToken> tokens, int from)
    {
        if (from <= 0)
        {
            return true;
        }

        ScienceToken before = tokens[from - 1];
        if (before.Kind == ScienceTokenKind.Other && !tokens[from].SpaceBefore && before.Text is ":" or "!" or "[" or "]" or "&" or "±" or "|")
        {
            // 16:9, |x|, 5!
            return false;
        }

        return before.Kind != ScienceTokenKind.Operator || before.Is('(') || (before.Is('-') && tokens[from].SpaceBefore);
    }

    /// <summary>Looks for a packed formula or identity around an equals sign, the longest left side first.</summary>
    private ScienceFormMatch? FindForm(string text, List<ScienceToken> tokens, int equals, int previous, int next)
    {
        bool symbolic = false;
        int right = equals + 1;
        while (right < next && right < equals + 60 && IsFormToken(tokens, right))
        {
            symbolic |= tokens[right].Kind == ScienceTokenKind.Name;
            right++;
        }

        int left = equals;
        while (left - 1 > previous && left > equals - 40 && IsFormToken(tokens, left - 1))
        {
            left--;
            symbolic |= tokens[left].Kind == ScienceTokenKind.Name;
        }

        if (!symbolic || left == equals || right == equals + 1)
        {
            return null;
        }

        // Drop a closing bracket that belongs to the sentence, and short words at the end.
        for (int end = right; end > equals + 1 && end >= right - 2; end--)
        {
            string rightText = ScienceText.CanonicalFormula(text[tokens[equals].Start..tokens[end - 1].End]);
            if (!_catalog.HasFormEnding(rightText))
            {
                continue;
            }

            for (int start = left; start < equals; start++)
            {
                if (start > left && !StartsCleanly(tokens, start))
                {
                    continue;
                }

                if (_catalog.TryFindForm(text[tokens[start].Start..tokens[end - 1].End], out var formula, out var form))
                {
                    return new ScienceFormMatch(formula, form, 0, new ScienceSpan(start, end));
                }
            }
        }

        return null;
    }

    private bool IsFormToken(List<ScienceToken> tokens, int i) =>
        IsMath(tokens, i) || tokens[i].Text is "±" or "∫" or "." or "∞";
}
