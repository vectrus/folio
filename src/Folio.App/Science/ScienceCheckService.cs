using System.Text.RegularExpressions;

namespace Folio.App.Science;

/// <summary>
/// Turns a passage into a report with the local pack and calculator. Same text and pack, same report.
/// </summary>
public sealed partial class ScienceCheckService
{
    public const int MaxCharacters = 400_000;
    private const int MaxPassage = 220;

    /// <summary>Symbols that often mean something else than the constant, such as the speed of a wave.</summary>
    private static readonly HashSet<string> ReusedSymbols = new(StringComparer.Ordinal)
    {
        "speed-of-light", "standard-gravity", "fine-structure", "euler",
    };

    [GeneratedRegex(@"(?<=[\p{L}\d])\*(?=\s|$|[.,;:=])|(?<=^|\s)\*(?=\p{L})", RegexOptions.CultureInvariant)]
    private static partial Regex EmphasisStar { get; }

    private readonly ScienceCatalog _catalog;
    private readonly ScienceExpressionParser _parser;
    private readonly ScienceClaimExtractor _extractor;

    public ScienceCheckService(ScienceCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _parser = new ScienceCalculator(catalog).Parser;
        _extractor = new ScienceClaimExtractor(catalog, _parser);
    }

    public ScienceCheckReport Check(string? text, string document, string scope)
    {
        string original = text ?? string.Empty;
        string read = original.Length > MaxCharacters ? original[..MaxCharacters] : original;
        return new Run(this, read).Execute() with
        {
            Document = string.IsNullOrWhiteSpace(document) ? "Untitled" : document,
            Scope = scope,
            UnreadCharacters = original.Length - read.Length,
        };
    }

    private sealed record Outcome(ScienceCheckStatus Status, string Local, string Note);

    /// <summary>A value the text gives, for example <c>m = 2 kg</c>.</summary>
    private sealed class Given
    {
        public required ScienceValue Value { get; init; }
        public required string Text { get; init; }
        public required int Start { get; init; }
        public required SegmentState Segment { get; init; }
        public bool Approximate { get; init; }

        /// <summary>Calculated by Folio; the text has not stated the outcome yet.</summary>
        public bool AwaitsClaim { get; set; }

        public bool Used { get; set; }
    }

    private sealed class SegmentState
    {
        public required ScienceSegment Segment { get; init; }
        public bool Handled { get; set; }
    }

    /// <summary>A formula whose values may come later in the section.</summary>
    private sealed class PendingFormula
    {
        public ScienceFormMatch? Match { get; init; }
        public string? Symbol { get; init; }
        public required List<ScienceToken> Left { get; init; }
        public required List<ScienceToken> Right { get; init; }
        public ScienceValue? Claimed { get; init; }
        public bool Approximate { get; init; }

        /// <summary>The text goes on with numbers filled in, and those are checked by themselves.</summary>
        public bool FilledIn { get; init; }

        public required string FormulaText { get; init; }
        public required string FullText { get; init; }
        public required int Start { get; init; }
    }

    private sealed class Run
    {
        private readonly ScienceCheckService _owner;
        private readonly string _original;
        private readonly MappedText _mapped;
        private readonly List<ScienceCheckRow> _rows = [];
        private readonly List<ScienceUncheckedPassage> _unchecked = [];
        private readonly List<ScienceHit> _lookups = [];
        private readonly HashSet<string> _lookupKeys = [];
        private readonly Dictionary<string, Given> _given = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ScienceValue> _values = new(StringComparer.Ordinal);
        private readonly List<Given> _allGiven = [];
        private readonly List<PendingFormula> _pending = [];

        public Run(ScienceCheckService owner, string original)
        {
            _owner = owner;
            _original = original;
            _mapped = ScienceText.NormalizeDocument(original);
        }

        public ScienceCheckReport Execute()
        {
            var states = new List<SegmentState>();
            foreach (ScienceSegment segment in _owner._extractor.Extract(_mapped.Text))
            {
                if (segment.IsHeading)
                {
                    EndSection();
                    continue;
                }

                var state = new SegmentState { Segment = segment };
                states.Add(state);
                foreach (ScienceClaim claim in segment.Claims)
                {
                    switch (claim.Kind)
                    {
                        case ScienceClaimKind.Constant:
                            CheckConstant(state, claim);
                            break;
                        case ScienceClaimKind.Spoken:
                            CheckSpoken(state, claim);
                            break;
                        default:
                            CheckEquation(state, claim);
                            break;
                    }
                }

                foreach (ScienceConstant constant in segment.Mentions)
                {
                    AddLookup(ScienceCatalog.ToHit(constant));
                }
            }

            EndSection();
            foreach (Given given in _allGiven.Where(g => !g.Used && g.Segment.Handled))
            {
                _unchecked.Add(new ScienceUncheckedPassage(given.Text, "A given value. Nothing local to compare it with.", given.Start));
            }

            var unusedGiven = _allGiven.Where(g => !g.Used).Select(g => g.Segment).ToHashSet();
            var usedGiven = _allGiven.Where(g => g.Used).Select(g => g.Segment).ToHashSet();
            foreach (SegmentState state in states.Where(s => !s.Handled))
            {
                bool hasGiven = unusedGiven.Contains(state);
                if ((usedGiven.Contains(state) && !hasGiven) || !IsPassage(state.Segment))
                {
                    continue;
                }

                string reason = hasGiven
                    ? "A given value. Nothing local to compare it with."
                    : HasQuantity(state.Segment)
                        ? "A number without a calculation or a constant that Folio knows."
                        : "No calculation, constant, or formula to check.";
                _unchecked.Add(new ScienceUncheckedPassage(
                    Quote(state.Segment.Start, state.Segment.End), reason, _mapped.SourceIndex(state.Segment.Start)));
            }

            return new ScienceCheckReport
            {
                Document = string.Empty,
                Scope = string.Empty,
                PackLabel = _owner._catalog.PackLabel,
                Rows = _rows.OrderBy(r => r.Start).ToList(),
                Lookups = _lookups,
                Unchecked = _unchecked.OrderBy(u => u.Start).ToList(),
            };
        }

        private static bool IsPassage(ScienceSegment segment)
        {
            int words = segment.Tokens.Count(t => t.Kind == ScienceTokenKind.Name);
            bool number = segment.Tokens.Any(t => t.Kind == ScienceTokenKind.Number);
            return words >= 3 || (number && words >= 1) || segment.Claims.Count > 0;
        }

        private static bool HasQuantity(ScienceSegment segment) =>
            segment.Tokens.Any(t => t.Kind == ScienceTokenKind.Number);

        // Claims

        private void CheckConstant(SegmentState state, ScienceClaim claim)
        {
            ScienceConstant constant = claim.Constant!;
            if (!TryEvaluate(state, claim.Sides[0], out ScienceValue? value, out ScienceCalculationException? error))
            {
                AddFailure(state, claim.Whole, error!);
                return;
            }

            if (constant.Dimension.IsNone && !value!.Dimension.IsNone)
            {
                return;
            }

            Outcome outcome = CompareConstant(constant, value!, claim.Approximate[0]);
            Add(state, claim.Whole, outcome);
            AddLookup(ScienceCatalog.ToHit(constant));

            // "the speed of light c = 3e8 m/s" also gives c for what follows.
            for (int i = claim.Whole.From; i < claim.Sides[0].From; i++)
            {
                ScienceToken token = state.Segment.Tokens[i];
                string key = ScienceText.CanonicalSymbol(token.Text);
                if (token.Kind == ScienceTokenKind.Name && outcome.Status is ScienceCheckStatus.Agrees or ScienceCheckStatus.RoundedAgreement &&
                    value!.Literal is { AlternativeScale: 0 } && constant.Symbols.Any(s => ScienceText.CanonicalSymbol(s) == key))
                {
                    SetValue(key, value, state, claim.Whole, claim.Approximate[0], used: true);
                }
            }
        }

        private void CheckSpoken(SegmentState state, ScienceClaim claim)
        {
            if (!TryEvaluate(state, claim.Sides[0], out ScienceValue? left, out _) ||
                !TryEvaluate(state, claim.Sides[1], out ScienceValue? right, out _))
            {
                return;
            }

            bool calculation = left!.HasOperator && left.HasNumber;
            bool conversion = left.Literal is { HasUnit: true } a && right!.Literal is { HasUnit: true } b &&
                              a.UnitText != b.UnitText && left.Dimension.SameAs(right.Dimension);
            if (calculation || conversion)
            {
                Add(state, claim.Whole, Compare(left, right!, claim.Approximate[1]));
                AddConstants(left, right!);
            }
        }

        private void CheckEquation(SegmentState state, ScienceClaim claim)
        {
            bool afterFormula = false;
            int first = claim.Sides.First(s => !s.IsEmpty || s == claim.Sides[^1]).From;
            for (int i = 0; i + 1 < claim.Sides.Count; i++)
            {
                ScienceSpan left = claim.Sides[i];
                ScienceSpan right = claim.Sides[i + 1];
                bool approximate = claim.Approximate[i + 1];
                var whole = new ScienceSpan(first, right.To);
                bool outcomeOfFormula = afterFormula;
                afterFormula = false;
                if (claim.Forms.FirstOrDefault(f => f.Side == i) is { } form)
                {
                    AddPendingForm(state, claim, i, form);
                    afterFormula = true;
                    continue;
                }

                if (left.IsEmpty || right.IsEmpty)
                {
                    continue;
                }

                if (outcomeOfFormula)
                {
                    // The formula on the left uses this side as its stated outcome.
                    if (!TryEvaluate(state, right, out _, out ScienceCalculationException? unread))
                    {
                        AddFailure(state, whole, unread!);
                    }

                    continue;
                }

                List<ScienceToken> tokens = state.Segment.Tokens;
                if (!ScienceClaimExtractor.EndsCleanly(tokens, right.To) || !ScienceClaimExtractor.StartsCleanly(tokens, left.From))
                {
                    AddUnchecked(state, whole, "Folio could not read the whole expression.");
                    continue;
                }

                string? symbol = BareSymbol(state, left);
                bool leftHasValue = TryEvaluate(state, left, out ScienceValue? leftValue, out ScienceCalculationException? leftError);
                bool rightHasValue = TryEvaluate(state, right, out ScienceValue? rightValue, out ScienceCalculationException? rightError);

                // "In that case F = 6 N" can pick up a stray word; the symbol next to the sign is what counts.
                if (symbol is null && leftError is { Kind: ScienceErrorKind.UnknownName or ScienceErrorKind.Syntax })
                {
                    symbol = LastSymbol(state, left);
                }

                if (symbol is not null)
                {
                    if (rightError?.Kind == ScienceErrorKind.UnknownName && IsSymbolicFormula(state, right))
                    {
                        AddPendingText(state, claim, i, symbol, whole);
                        afterFormula = true;
                        continue;
                    }

                    bool stated = i + 2 < claim.Sides.Count;
                    CheckSymbol(state, symbol, rightValue, rightError, whole, approximate, stated);
                    continue;
                }

                if (leftHasValue && rightHasValue)
                {
                    // A power of ten is one token that is longer than its number.
                    bool isPower = tokens[left.From].End - tokens[left.From].Start > tokens[left.From].Text.Length &&
                                   (left.From == 0 || tokens[left.From - 1].Text is "," or ";");
                    if (leftValue!.Literal is { HasUnit: false } && rightValue!.Literal is not null && !isPower)
                    {
                        // "50% of 80 = 40": a lone number is the end of something Folio did not read. "10^3 = 1000" is complete.
                        AddUnchecked(state, whole, "Folio could not read the whole expression.");
                        continue;
                    }

                    Add(state, whole, Compare(leftValue!, rightValue!, approximate));
                    AddConstants(leftValue!, rightValue!);
                }
                else
                {
                    AddFailure(state, whole, leftError ?? rightError!);
                }
            }
        }

        private void CheckSymbol(
            SegmentState state,
            string symbol,
            ScienceValue? value,
            ScienceCalculationException? error,
            ScienceSpan whole,
            bool approximate,
            bool stated)
        {
            if (value is null)
            {
                AddFailure(state, whole, error!);
                return;
            }

            if (_given.TryGetValue(symbol, out Given? known))
            {
                if (known.AwaitsClaim && value.Literal is not null)
                {
                    // Calculated earlier, stated here.
                    known.AwaitsClaim = false;
                    known.Used = true;
                    AddRow(state, known.Text + "; " + Quote(state, whole), Compare(known.Value, value, approximate), SourceStart(state, whole));
                    return;
                }

                if (known.Value.Dimension.SameAs(value.Dimension) && ScienceNumber.Close(known.Value.Value, value.Value))
                {
                    known.AwaitsClaim &= value.Literal is null;
                    if (value.Literal is null)
                    {
                        Add(state, whole, Compare(known.Value, value, approximate));
                    }

                    return;
                }
            }
            else if (value.HasNumber && MatchConstant(symbol, value) is { } constant)
            {
                Outcome outcome = CompareConstant(constant, value, approximate);
                bool reused = (ReusedSymbols.Contains(constant.Id) || value.Literal is null) && outcome.Status == ScienceCheckStatus.Disagrees &&
                              Math.Abs(value.Value - constant.SiValue) > 0.1 * constant.SiValue && !NamesConstant(state, constant);
                if (!reused)
                {
                    Add(state, whole, outcome);
                    AddLookup(ScienceCatalog.ToHit(constant));
                    if (outcome.Status is ScienceCheckStatus.Agrees or ScienceCheckStatus.RoundedAgreement)
                    {
                        SetValue(symbol, value, state, whole, approximate, used: true);
                    }

                    return;
                }
            }

            if (value.Literal is { AlternativeScale: > 0 and < 1 })
            {
                AddUnchecked(state, whole, "The comma can separate thousands or decimals. Write the number without it, or with a point.");
                return;
            }

            if (symbol[0] == 'Δ' && value.IsCelsius && value.Literal is { } literal)
            {
                // A temperature difference in °C is the same number in kelvin.
                value = value with
                {
                    Value = value.Value - literal.UnitOffset,
                    IsCelsius = false,
                    Literal = literal with { UnitOffset = 0 },
                };
            }

            SetValue(symbol, value, state, whole, approximate, used: false, awaitsClaim: value.Literal is null && !stated);
            AddConstants(value);
            _given[symbol].Used |= stated;
        }

        /// <summary>A formula that is not in the pack. Its values may still follow in the text.</summary>
        private void AddPendingText(SegmentState state, ScienceClaim claim, int side, string symbol, ScienceSpan whole)
        {
            ScienceSpan right = claim.Sides[side + 1];
            (ScienceValue? claimed, bool approximate, ScienceSpan end) = StatedOutcome(state, claim, side, whole);
            _pending.Add(new PendingFormula
            {
                Symbol = symbol,
                Left = [],
                Right = state.Segment.Tokens.GetRange(right.From, right.To - right.From),
                Claimed = claimed,
                Approximate = approximate,
                FilledIn = claimed is { Literal: null },
                FormulaText = Quote(state, whole),
                FullText = Quote(state, end),
                Start = SourceStart(state, whole),
            });
            state.Handled = true;
        }

        /// <summary>The next side of a chain: the 6 N in <c>F = m a = 6 N</c>.</summary>
        private (ScienceValue? Value, bool Approximate, ScienceSpan Whole) StatedOutcome(
            SegmentState state, ScienceClaim claim, int side, ScienceSpan whole)
        {
            int next = side + 2;
            return next < claim.Sides.Count && claim.Forms.All(f => f.Side != side + 1) &&
                   TryEvaluate(state, claim.Sides[next], out ScienceValue? value, out _)
                ? (value, claim.Approximate[next], new ScienceSpan(whole.From, claim.Sides[next].To))
                : (null, false, whole);
        }

        private void AddPendingForm(SegmentState state, ScienceClaim claim, int side, ScienceFormMatch match)
        {
            List<ScienceToken> tokens = state.Segment.Tokens;
            (ScienceValue? claimed, bool approximate, ScienceSpan end) = StatedOutcome(state, claim, side, match.Whole);

            string? symbol = match.Whole.From < tokens.Count && claim.Sides[side].To - claim.Sides[side].From == 1
                ? ScienceText.CanonicalSymbol(tokens[claim.Sides[side].From].Text)
                : null;
            _pending.Add(new PendingFormula
            {
                Match = match,
                Symbol = symbol,
                Left = Tokens(match.Form.Left),
                Right = Tokens(match.Form.Right),
                Claimed = claimed,
                Approximate = approximate,
                FilledIn = claimed is { Literal: null },
                FormulaText = Quote(state, match.Whole),
                FullText = Quote(state, end),
                Start = SourceStart(state, match.Whole),
            });
            AddLookup(ScienceCatalog.ToHit(match.Formula));
            state.Handled = true;

            static List<ScienceToken> Tokens(string? form)
            {
                if (form is null)
                {
                    return [];
                }

                string plain = ScienceText.NormalizeExpression(form);
                return ScienceExpressionParser.Tokenize(plain, 0, plain.Length);
            }
        }

        // Values and formulas of a section

        private void SetValue(
            string symbol, ScienceValue value, SegmentState state, ScienceSpan whole, bool approximate, bool used, bool awaitsClaim = false)
        {
            if (_given.ContainsKey(symbol))
            {
                // The symbol gets a new value, so finish the formulas that used the old one.
                ResolvePending(final: false);
            }

            var given = new Given
            {
                Value = value,
                Text = Quote(state, whole),
                Start = SourceStart(state, whole),
                Segment = state,
                Approximate = approximate,
                AwaitsClaim = awaitsClaim,
                Used = used,
            };
            _given[symbol] = given;
            _values[symbol] = value;
            _allGiven.Add(given);
        }

        private void EndSection()
        {
            ResolvePending(final: true);
            _given.Clear();
            _values.Clear();
        }

        private void ResolvePending(bool final)
        {
            foreach (PendingFormula formula in _pending.ToList())
            {
                if (TryResolve(formula))
                {
                    _pending.Remove(formula);
                }
                else if (final)
                {
                    _pending.Remove(formula);
                    AddUnresolved(formula);
                }
            }
        }

        private void AddUnresolved(PendingFormula formula)
        {
            if (formula.Match is { } match)
            {
                _rows.Add(new ScienceCheckRow(
                    formula.FormulaText,
                    "Matches the catalog: " + match.Formula.Name,
                    ScienceCheckStatus.Agrees,
                    "Holds for: " + match.Formula.Regime,
                    formula.Start));
                if (formula.Claimed is not null && !formula.FilledIn)
                {
                    _unchecked.Add(new ScienceUncheckedPassage(
                        formula.FullText, "The outcome needs values that the text does not give.", formula.Start));
                }

                return;
            }

            if (formula.FilledIn)
            {
                return;
            }

            _rows.Add(new ScienceCheckRow(
                formula.FullText,
                "No match in the local pack",
                ScienceCheckStatus.UnknownConstantOrFormula,
                "This does not mean the formula is wrong.",
                formula.Start));
        }

        private bool TryResolve(PendingFormula formula)
        {
            if (formula.Right.Count == 0 || !TryBind(formula, formula.Right, out var variables, out var used))
            {
                return false;
            }

            ScienceValue? claimed = formula.Claimed;
            bool approximate = formula.Approximate;
            string text = formula.FullText;
            if (claimed is null)
            {
                if (formula.Symbol is not null)
                {
                    if (!_given.TryGetValue(formula.Symbol, out Given? stated))
                    {
                        return false;
                    }

                    claimed = stated.Value;
                    approximate |= stated.Approximate;
                    used.Add(stated);
                    text += "; " + stated.Text;
                }
                else if (TryBind(formula, formula.Left, out var leftVariables, out var leftUsed))
                {
                    try
                    {
                        claimed = _owner._parser.Evaluate(formula.Left, 0, formula.Left.Count, leftVariables);
                        used.AddRange(leftUsed);
                    }
                    catch (ScienceCalculationException)
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }
            }

            ScienceValue local;
            try
            {
                local = _owner._parser.Evaluate(formula.Right, 0, formula.Right.Count, variables);
            }
            catch (ScienceCalculationException ex) when (ex.Kind == ScienceErrorKind.Dimension && formula.Match is not null)
            {
                _rows.Add(new ScienceCheckRow(text, "No value: the units do not combine", ScienceCheckStatus.UnitMismatch, ex.Message, formula.Start));
                return true;
            }
            catch (ScienceCalculationException)
            {
                return false;
            }

            bool bothSides = formula.Symbol is null && formula.Claimed is null;
            Outcome outcome = bothSides ? Compare(claimed, local, approximate) : Compare(local, claimed, approximate);
            if (formula.Match is null && outcome.Status == ScienceCheckStatus.UnitMismatch && local.Constants.Count > 0)
            {
                return false;
            }

            if (formula.Match is { } match)
            {
                outcome = outcome with
                {
                    Note = (outcome.Note + " " + $"Uses {match.Formula.Name}. Holds for: {match.Formula.Regime}.").Trim(),
                };
            }

            _rows.Add(new ScienceCheckRow(text, outcome.Local, outcome.Status, outcome.Note, formula.Start));
            AddConstants(local);
            foreach (Given given in used)
            {
                given.Used = true;
            }

            return true;
        }

        /// <summary>
        /// Values for every symbol of a formula. A constant counts only when the formula itself names it,
        /// so the k of a spring never becomes the Boltzmann constant.
        /// </summary>
        private bool TryBind(
            PendingFormula formula, List<ScienceToken> tokens, out Dictionary<string, ScienceValue> variables, out List<Given> used)
        {
            variables = new Dictionary<string, ScienceValue>(StringComparer.Ordinal);
            used = [];
            if (tokens.Count == 0)
            {
                return false;
            }

            foreach (ScienceToken token in tokens.Where(t => t.Kind == ScienceTokenKind.Name))
            {
                string key = ScienceText.CanonicalSymbol(token.Text);
                if (ScienceExpressionParser.IsFunction(token.Text) || key == "π" || variables.ContainsKey(key))
                {
                    continue;
                }

                if (_given.TryGetValue(key, out Given? given))
                {
                    variables[key] = given.Value;
                    used.Add(given);
                    continue;
                }

                if (formula.Match is null)
                {
                    if (_owner._parser.IsConstantSymbol(token.Text))
                    {
                        continue;
                    }

                    return false;
                }

                string? named = formula.Match.Formula.Constants.FirstOrDefault(c => ScienceText.CanonicalSymbol(c) == key);
                if (named is null || _owner._catalog.ConstantsForSymbol(named) is not [var constant, ..])
                {
                    return false;
                }

                variables[key] = new ScienceValue(constant.SiValue, constant.Dimension) { Constants = [constant] };
            }

            return true;
        }

        // Comparison

        private Outcome CompareConstant(ScienceConstant constant, ScienceValue claimed, bool approximate)
        {
            var local = new ScienceValue(constant.SiValue, constant.Dimension) { Constants = [constant], HasUnit = !constant.Dimension.IsNone };
            string name = constant.DisplayValue + ", " + constant.Name;
            if (constant.Id == "avogadro" && !claimed.HasUnit)
            {
                local = local with { Dimension = ScienceDimension.None, HasUnit = false };
            }
            else if (constant.Dimension.SameAs(new ScienceDimension(1, 0, 0, 0, 0, 0, 0)) &&
                     claimed.Dimension.SameAs(new ScienceDimension(1, 2, -2, 0, 0, 0, 0)))
            {
                return new Outcome(
                    ScienceCheckStatus.NotCheckedLocally, name, "This is an energy. Write a mass as MeV/c^2 to check it.");
            }

            Outcome outcome = Compare(local, claimed, approximate, constant);
            string note = outcome.Note;
            if (outcome.Status == ScienceCheckStatus.Disagrees && ScienceNumber.Close(local.Value, claimed.Value, 2e-4))
            {
                note = "Very close to the CODATA 2022 value. An older edition may give this number.";
            }

            bool sameUnit = claimed.Literal is not { HasUnit: true } literal || ScienceNumber.Close(constant.SiValue, constant.Value * literal.UnitFactor);
            return outcome with { Local = sameUnit ? name : outcome.Local + ", " + constant.Name, Note = note };
        }

        private static Outcome Compare(ScienceValue left, ScienceValue right, bool approximate, ScienceConstant? constant = null)
        {
            // The written number is the claim; the other side is what Folio calculated.
            (ScienceValue local, ScienceValue claimed) = right.Literal is null && left.Literal is not null ? (right, left) : (left, right);
            string si = Show(local, null);
            if (!local.Dimension.SameAs(claimed.Dimension))
            {
                if (local.UnitMayBeValue || claimed.UnitMayBeValue)
                {
                    return new Outcome(ScienceCheckStatus.NotCheckedLocally, si, "A letter can be a unit or a value given in the text.");
                }

                if (!claimed.HasUnit || !local.HasUnit)
                {
                    return new Outcome(ScienceCheckStatus.NotCheckedLocally, si, "One side has no unit.");
                }

                ScienceConstant? assumed = constant is null
                    ? local.Constants.Concat(claimed.Constants).FirstOrDefault(c => !c.Dimension.IsNone)
                    : null;
                return assumed is null
                    ? new Outcome(
                        ScienceCheckStatus.UnitMismatch, si,
                        $"The local result is {ScienceCalculator.Describe(local.Dimension)}; the claim is {ScienceCalculator.Describe(claimed.Dimension)}.")
                    : new Outcome(
                        ScienceCheckStatus.NotCheckedLocally, si,
                        $"The units differ. Folio read a letter as the {assumed.Name}; the text may mean something else.");
            }

            string shown = Show(local, claimed.Literal);
            double uncertainty = constant?.SiUncertainty ?? 0;
            if (ScienceNumber.Close(local.Value, claimed.Value) || Math.Abs(local.Value - claimed.Value) <= uncertainty)
            {
                return new Outcome(ScienceCheckStatus.Agrees, shown, string.Empty);
            }

            if (claimed.Literal is { } literal)
            {
                double localNumber = local.InUnit(literal);
                double claimNumber = claimed.InUnit(literal);
                bool loose = approximate || constant is not null;
                if (IsRounded(localNumber, claimNumber, loose ? literal.CertainDigits : literal.WrittenDigits))
                {
                    return new Outcome(ScienceCheckStatus.RoundedAgreement, shown, string.Empty);
                }

                double other = claimNumber * literal.AlternativeScale;
                if (literal.AlternativeScale > 0 &&
                    (ScienceNumber.Close(localNumber, other) ||
                     IsRounded(localNumber, other, loose ? literal.AlternativeDigits : literal.WrittenDigits)))
                {
                    return new Outcome(
                        ScienceCheckStatus.RoundedAgreement, shown, $"Read as {ScienceNumber.Format(other, 12)}.");
                }

                if (constant is null && local.Constants.FirstOrDefault(c => !c.Dimension.IsNone) is { } used)
                {
                    // Texts often use 9.81 or 3e8, which moves the last digit.
                    double limit = local.Constants.Any(c => c.Id == "standard-gravity") ? 0.021 : 0.003;
                    if (ScienceNumber.Close(localNumber, claimNumber, limit))
                    {
                        return new Outcome(
                            ScienceCheckStatus.RoundedAgreement, shown,
                            $"Differs by {Percent(localNumber, claimNumber)}. Folio used {used.Name} {used.ValueText} {used.Unit}; the text may use a rounded value.");
                    }
                }

            }
            else
            {
                // Two calculations: the numbers in them set the precision. Measured values may have two digits.
                if (constant is null)
                {
                    shown = $"{Show(left, null)} and {Show(right, null)}";
                }

                int digits = Math.Clamp(Math.Min(local.FewestDigits, claimed.FewestDigits), local.HasUnit ? 2 : 3, 12);
                if (ScienceNumber.Close(local.Value, claimed.Value, 0.5 * Math.Pow(10, 1 - digits)))
                {
                    return new Outcome(
                        ScienceCheckStatus.RoundedAgreement, shown,
                        constant is null ? $"The two sides differ by {Percent(local.Value, claimed.Value)}." : string.Empty);
                }
            }

            if (local.UsedAngleWithoutUnit || claimed.UsedAngleWithoutUnit)
            {
                return new Outcome(
                    ScienceCheckStatus.NotCheckedLocally, shown, "Folio read the angle in radians. Write 30° for degrees.");
            }

            return new Outcome(ScienceCheckStatus.Disagrees, shown, string.Empty);
        }

        private static bool IsRounded(double local, double claim, int digits)
        {
            if (local == 0)
            {
                return claim == 0;
            }

            double step = Math.Pow(10, Math.Floor(Math.Log10(Math.Abs(local))) - digits + 1);
            double difference = Math.Abs(local - claim);

            // Exactly half can go up or down (0.125 → 0.12), but 7/2 is not 3.
            return difference < 0.5 * step * (1 - 1e-9) ||
                   (digits >= 2 && difference <= 0.5 * step * (1 + 1e-9)) ||
                   ScienceNumber.Close(ScienceNumber.RoundSignificant(local, digits), claim) ||
                   (digits >= 3 && ScienceNumber.Close(ScienceNumber.TruncateSignificant(local, digits), claim));
        }

        private static string Percent(double local, double claim) =>
            ScienceNumber.Format(100 * Math.Abs(local - claim) / Math.Abs(local), 2) + "%";

        private static string Show(ScienceValue value, ScienceLiteral? unit)
        {
            if (unit is { HasUnit: true })
            {
                int digits = Math.Clamp(unit.WrittenDigits + 2, 6, 12);
                string number = ScienceNumber.Format(value.InUnit(unit), digits);
                return unit.UnitText is "%" or "°" ? number + unit.UnitText : number + " " + unit.UnitText;
            }

            int plain = unit is null ? 6 : Math.Clamp(unit.WrittenDigits + 2, 6, 12);
            return (ScienceNumber.Format(value.Value, plain) + " " + value.Dimension).TrimEnd();
        }

        // Helpers

        private bool TryEvaluate(
            SegmentState state, ScienceSpan span, out ScienceValue? value, out ScienceCalculationException? error)
        {
            value = null;
            error = null;
            if (span.IsEmpty)
            {
                error = new ScienceCalculationException(ScienceErrorKind.Syntax, "Folio could not read the expression.");
                return false;
            }

            List<ScienceToken> tokens = state.Segment.Tokens;
            if (OnlyUnits(tokens, span) && TryUnitsOnly(tokens, span, out ScienceValue? quantity) && quantity!.Literal is not null)
            {
                // "7 kg m/s" stays a quantity when the text also gives m = 2 kg.
                value = quantity;
                return true;
            }

            try
            {
                value = _owner._parser.Evaluate(tokens, span.From, span.To, _values);
            }
            catch (ScienceCalculationException ex)
            {
                if (ex.Kind == ScienceErrorKind.Ambiguous && OnlyUnits(tokens, span) && TryUnitsOnly(tokens, span, out value))
                {
                    return true;
                }

                error = ex.Kind == ScienceErrorKind.Dimension && IsUncertainSum(tokens, span)
                    ? new ScienceCalculationException(ScienceErrorKind.Ambiguous, "Folio could not read this as one calculation.")
                    : ex;
                return false;
            }

            for (int i = span.From; i < span.To; i++)
            {
                if (tokens[i].Kind == ScienceTokenKind.Name && !IsUnitAfterNumber(tokens, i, span.From) &&
                    _given.TryGetValue(ScienceText.CanonicalSymbol(tokens[i].Text), out Given? given) && span.To - span.From > 1)
                {
                    given.Used = true;
                }
            }

            return true;
        }

        /// <summary>A given value shares its letter with a unit here, and every letter can be a unit.</summary>
        private bool OnlyUnits(List<ScienceToken> tokens, ScienceSpan span)
        {
            bool shared = false;
            for (int i = span.From; i < span.To; i++)
            {
                if (tokens[i].Kind != ScienceTokenKind.Name)
                {
                    continue;
                }

                if (i == span.From || !_owner._parser.IsUnit(tokens[i].Text))
                {
                    return false;
                }

                shared |= _values.ContainsKey(ScienceText.CanonicalSymbol(tokens[i].Text));
            }

            return shared;
        }

        private bool TryUnitsOnly(List<ScienceToken> tokens, ScienceSpan span, out ScienceValue? value)
        {
            try
            {
                value = _owner._parser.Evaluate(tokens, span.From, span.To) with { UnitMayBeValue = true };
                return true;
            }
            catch (ScienceCalculationException)
            {
                value = null;
                return false;
            }
        }

        private static bool IsUnitAfterNumber(List<ScienceToken> tokens, int i, int from) =>
            i > from && tokens[i - 1].Kind == ScienceTokenKind.Number;

        /// <summary>A sum with a range (3-5 m) or a letter that Folio reads as a constant is no proof of a unit error.</summary>
        private bool IsUncertainSum(List<ScienceToken> tokens, ScienceSpan span)
        {
            for (int i = span.From; i < span.To; i++)
            {
                if (tokens[i].Is('-') && !tokens[i].SpaceBefore && i > span.From && i + 1 < span.To &&
                    tokens[i - 1].Kind == ScienceTokenKind.Number && tokens[i + 1].Kind == ScienceTokenKind.Number)
                {
                    return true;
                }

                if (tokens[i].Kind == ScienceTokenKind.Name && !IsUnitAfterNumber(tokens, i, span.From) &&
                    !_values.ContainsKey(ScienceText.CanonicalSymbol(tokens[i].Text)) &&
                    _owner._parser.IsConstantSymbol(tokens[i].Text) && tokens[i].Text is not ("π" or "pi"))
                {
                    return true;
                }
            }

            return false;
        }

        private string? BareSymbol(SegmentState state, ScienceSpan span) =>
            span.To - span.From == 1 ? LastSymbol(state, span) : null;

        private string? LastSymbol(SegmentState state, ScienceSpan span)
        {
            List<ScienceToken> tokens = state.Segment.Tokens;
            ScienceToken last = tokens[span.To - 1];
            if (last.Kind != ScienceTokenKind.Name || ScienceExpressionParser.IsFunction(last.Text) || last.Text is "°" or "°C")
            {
                return null;
            }

            if (IsUnitAfterNumber(tokens, span.To - 1, span.From))
            {
                return null;
            }

            bool alone = span.To - span.From == 1 || (last.SpaceBefore && tokens[span.To - 2].Kind != ScienceTokenKind.Operator);
            return alone ? ScienceText.CanonicalSymbol(last.Text) : null;
        }

        /// <summary>An equation between symbols, as opposed to a word or an unreadable number.</summary>
        private static bool IsSymbolicFormula(SegmentState state, ScienceSpan span)
        {
            List<ScienceToken> tokens = state.Segment.Tokens;
            if (tokens[span.To - 1].Kind == ScienceTokenKind.Operator && !tokens[span.To - 1].Is(')'))
            {
                return false;
            }

            bool symbol = false;
            bool structure = false;
            for (int i = span.From; i < span.To; i++)
            {
                if (tokens[i].Kind == ScienceTokenKind.Name)
                {
                    symbol = true;
                    structure |= i > span.From;
                }
                else
                {
                    structure |= tokens[i].Kind == ScienceTokenKind.Operator;
                }
            }

            return symbol && structure;
        }

        private ScienceConstant? MatchConstant(string symbol, ScienceValue value) =>
            _owner._catalog.ConstantsForSymbol(symbol).FirstOrDefault(c => c.Dimension.SameAs(value.Dimension));

        private static bool NamesConstant(SegmentState state, ScienceConstant constant) =>
            state.Segment.Mentions.Contains(constant) ||
            state.Segment.Tokens.Any(t => constant.ContextWords.Contains(t.Text, StringComparer.OrdinalIgnoreCase));

        private void AddFailure(SegmentState state, ScienceSpan whole, ScienceCalculationException error)
        {
            if (error.Kind == ScienceErrorKind.Dimension)
            {
                Add(state, whole, new Outcome(ScienceCheckStatus.UnitMismatch, "No value: the units do not combine", error.Message));
                return;
            }

            AddUnchecked(state, whole, error.Message);
        }

        private void Add(SegmentState state, ScienceSpan whole, Outcome outcome) =>
            AddRow(state, Quote(state, whole), outcome, SourceStart(state, whole));

        private void AddRow(SegmentState state, string claim, Outcome outcome, int start)
        {
            state.Handled = true;
            if (outcome.Status == ScienceCheckStatus.NotCheckedLocally)
            {
                _unchecked.Add(new ScienceUncheckedPassage(claim, $"{outcome.Note} Local value: {outcome.Local}.", start));
                return;
            }

            _rows.Add(new ScienceCheckRow(claim, outcome.Local, outcome.Status, outcome.Note, start));
        }

        private void AddUnchecked(SegmentState state, ScienceSpan whole, string reason)
        {
            state.Handled = true;
            _unchecked.Add(new ScienceUncheckedPassage(Quote(state, whole), reason, SourceStart(state, whole)));
        }

        private void AddConstants(params ScienceValue[] values)
        {
            foreach (ScienceConstant constant in values.SelectMany(v => v.Constants))
            {
                AddLookup(ScienceCatalog.ToHit(constant));
            }
        }

        private void AddLookup(ScienceHit hit)
        {
            if (_lookupKeys.Add(hit.Kind + ":" + hit.Id))
            {
                _lookups.Add(hit);
            }
        }

        private int SourceStart(SegmentState state, ScienceSpan span) =>
            _mapped.SourceIndex(state.Segment.Tokens[Math.Min(span.From, state.Segment.Tokens.Count - 1)].Start);

        private string Quote(SegmentState state, ScienceSpan span) => span.IsEmpty
            ? Quote(state.Segment.Start, state.Segment.End)
            : Quote(state.Segment.Tokens[span.From].Start, state.Segment.Tokens[span.To - 1].End);

        /// <summary>The original words, not the normalized notation.</summary>
        private string Quote(int start, int end)
        {
            int from = _mapped.SourceIndex(start);
            int to = Math.Max(from, _mapped.SourceIndex(end));
            string text = _original[from..to];
            if (to < _original.Length && _original[to] == ')' && text.Count(c => c == '(') > text.Count(c => c == ')'))
            {
                text += ")";
            }

            text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Replace("**", string.Empty).Replace("`", string.Empty).Replace("$", string.Empty);
            text = EmphasisStar.Replace(text, string.Empty).Trim();
            return text.Length <= MaxPassage ? text : text[..MaxPassage].TrimEnd() + "…";
        }
    }
}
