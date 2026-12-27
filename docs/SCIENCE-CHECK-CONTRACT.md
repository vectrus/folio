# Science check: data contract

Frozen in S0 of [ORCHESTRATOR-LOCAL-SCIENCE.md](ORCHESTRATOR-LOCAL-SCIENCE.md) on 27 December 2026. Code and tests follow this file.

## Boundaries

- Check science is offline. It calls no model, no web search, and no web page.
- A numerical check is not a proof. No status says `proved`.
- Folio never changes the document by itself. Insert needs a confirmation.
- Reports are written to the library only when a person saves.
- Extra packs: not approved for this release. Only the bundled pack ships.

## Units library

`UnitsNet` is not used. The units needed here fit in one JSON table, and Folio needs its own rules for ambiguous symbols (`h` is both hour and Planck constant). No package was added.

## Pack files

Folder: `src/Folio.App/Science/pack/`, copied next to the program as `Science/pack/`.

| File | Content |
|---|---|
| `pack.json` | `id`, `version`, `sources` (each with `title`, `url`, `retrieved`) |
| `constants.json` | `id`, `name`, `aliases`, `symbols`, `value` (text, as published), `unit`, `uncertainty`, `exact`, `source`, optional `contextWords` |
| `units.json` | `prefixes`; `units` with `symbol`, `names`, `factor` to SI, `dim`, optional `offset`, `prefixable`; one `source` for the table |
| `formulas.json` | `id`, `name`, `aliases`, `forms`, `symbols`, `unit`, `regime`, `source`, optional `constants` |
| `identities.json` | `id`, `name`, `aliases`, `forms`, `regime`, `source` |

`source` is a key in `pack.json`; the loader resolves it to title, address, and date. `retrieved` is the date the NIST table was read, or the date a textbook link was checked.

A `forms` entry is `text` or `text | left == right`. The second part is what the calculator can evaluate once every symbol has a value.

A missing or damaged pack makes Check science refuse with a reason. The rest of Folio still opens.

## Expressions

Numbers, `+ - * / ^`, parentheses, `sqrt`, `sin`, `cos`, `tan` (radians, or degrees with `°`), `ln`, `log` (base 10), `exp`, `abs`, `pi`, `e`, named constants, and units. Common LaTeX and Unicode spellings (`\times`, `10⁸`, `½`, `\frac{a}{b}`) are read as well.

| Case | Rule |
|---|---|
| Letter after a number | A unit: `5 m` is metres |
| Letter elsewhere | A value given in the text first, then a constant. A unit only after a spaced `*` or `/` that follows a number |
| `e` | Euler's number. The elementary charge is recognised by name, or as `e = … C` |
| `a × 10^b` | One number, also after a division |
| `J/kg K` | Ambiguous, so not checked. Write `J/(kg K)` |
| `1,234` | Thousands or decimals. Not checked inside a calculation. As the stated outcome, both readings are tried. The same holds for `300.000`. `3,5` is a decimal comma; `299,792,458` is thousands |
| `100 - 20%` | Can mean two things, so not checked |
| `°C` | Converts alone. Arithmetic with it is refused; use `K` |

Given values (`m = 2 kg`) stay valid until the next heading.

## Comparison

1. Both sides are converted to SI.
2. `agrees`: equal within one part in 10⁹, or within the published uncertainty of a constant.
3. `rounded agreement`: the local value, rounded to the digits written in the claim, equals the claim. With three or more digits, cutting off is accepted as well as rounding (`3.1415` for π).
4. Digits: `3×10^8` has one significant digit. Trailing zeros in a whole number (`300000`) count as written digits in a calculation. They do not count when the claim is about a constant, or says "about" or `≈`.
5. `unit mismatch`: the two sides are different kinds of quantity, or a sum mixes kinds.
6. A claim without a unit, where the local result has one, is `not checked locally`.
7. Division by zero, unknown names, and unreadable input become `not checked locally` with a reason. They do not reach the window as an error.
8. Two calculations (`P V = n R T`) are compared to the precision of their numbers: at least two digits with units, three without. The note shows the difference.
9. A result that uses a packed constant may differ by 0.3%, or 2.1% for `g`, because texts use 3×10⁸ or 9.81. This counts as `rounded agreement`, and the note shows the difference.
10. A lone number before the equals sign (`50% of 80 = 40` leaves `80 = 40`) is not a claim.
11. `c`, `g`, `e`, and `α` are often used for other quantities. If such a value is more than 10% off and the sentence does not name the constant, it is not checked; the reason shows the packed value.

## Status values

`agrees`, `rounded agreement`, `disagrees`, `unit mismatch`, `unknown constant or formula`, `not checked locally`.

## Report

```markdown
# Local science check

- Document: …
- Selection or scope: …
- Pack: folio-science-pack <version>
- Engine: local
- Model tokens: 0
- Limit: a numerical check is not a proof, and a catalog value is not a measurement in this document

## Checked

| Claim | Local result | Status |

## Lookups

## Not checked locally
```

Long documents: the report lists at most 40 unchecked passages and counts the rest. Text beyond 400,000 characters is not read, and the report says so.

## Differences from the plan

- `Checked` gets a fourth column, `Note`, when at least one row needs an explanation.
- Rules 3 (cutting off), 4 (trailing zeros), and 8 to 11 are more precise than the plan. A test on ordinary prose showed that they are needed. They prevent false `disagrees` results.
- Research copies attached sources to a linked project automatically. Local check reports are skipped there and are stored only on **Save to library**.

## Findings F1 to F11

From `ORCHESTRATOR-LOCAL-SCIENCE.md`. All are fixed; no finding is deferred.

| Finding | What changed | Covered by |
|---|---|---|
| F1 Checking a passage always calls a model | Check science runs in the app | `ScienceCheckUiTests.FalseCalculation_ShowsDisagrees_AndOffersOnlyWhatTheHostAllows`, `ScienceCheckUiTests.CheckWindow_HasNoModelOrNetworkCode` |
| F2 Editor menus offer only AI actions | Check science… in both menus, Ctrl+Shift+K | `ScienceCheckUiTests.EditorMenu_KeepsTheAiActions_AndAddsTheCheck` |
| F3 No catalogue, units, or calculator | `Science/` folder and the bundled pack | `ScienceCatalogTests`, `ScienceCalculatorTests` |
| F4 Skills leave the arithmetic to a model | The local report can be attached; seed skills are unchanged | `LocalCheckSourceTests.ResearchPrompts_GetTheReportAndOneInstruction_OnlyWithACheck` |
| F5 Seed skills are written only once | No skill was edited; the instruction is in the prompt | `LocalCheckSourceTests.BlogPrompts_GetTheReportAndOneInstruction_OnlyWithACheck` |
| F6 Research panes only feed the chat | Check science beside Add selection to chat | `ScienceCheckUiTests.ResearchResult_IsCheckedLocally_AndAddToChatStaysAsItWas` |
| F7 A Discuss quote waits for a model | Check science beside Quote selection | `ScienceCheckUiTests.Discuss_ChecksTheQuoteFirst_ThenTheSelection_AndSendsNothing` |
| F8 No source kind for a local check | `SessionSourceKind.LocalCheck` | `LocalCheckSourceTests.IsListedAsLocalCheck_AndTheSameReportIsAddedOnce`, `LocalCheckSourceTests.SavedResearch_RestoresTheCheckAsALocalCheck` |
| F9 No place in the packing order | First among the session sources; the order of the packer is unchanged | `LocalCheckSourceTests.LongBook_DoesNotPushTheReportOut` |
| F10 A web snippet is not a calculation | Numbers are calculated locally, with the source of each constant | `ScienceCheckServiceTests` |
| F11 Unverified numbers have no machine check | The report goes along to Research selection | `LocalCheckSourceTests.SelectionResearch_GetsTheReportOnlyWhenItIsPassed`, `ScienceCheckUiTests.ResearchUnchecked_IsOffWhenAllIsChecked_AndOnlyAsksTheCaller` |

Measured for F9, with 48,000 characters allowed, a document of 20,000, a book of 102,000, and web results of 30,000: the report (492) stayed whole, the session sources stayed at 16,014, and the web results shrank to 11,984.

## A larger pack later

No extra pack ships. A later pack would use the same five JSON files in its own folder, be read after the bundled pack, and be named in the report when it answers. It would be installed only after a click. `ScienceCatalog` reads one folder today, so that part still has to be written.
