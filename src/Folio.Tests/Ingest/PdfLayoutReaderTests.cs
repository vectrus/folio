using System.Text;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class PdfLayoutReaderTests
{
    private const double Size = 10;
    private const double Advance = 5;

    [Fact]
    public void Extract_SeparatesWords_WhenThePdfHasNoSpaceCharacters()
    {
        // The way LaTeX writes it: words are placed by moving the pen, there is no space in the file.
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            byte[] pdf = FixtureFactory.BuildMinimalPdf("PLACEHOLDER");
            string source = Encoding.ASCII.GetString(pdf);
            const string shown = "[(It)-333(is)-333(late,)-333(and)-333(the)-333(house)-333(is)-333(quiet)] TJ";
            string changed = source.Replace("(PLACEHOLDER) Tj", shown, StringComparison.Ordinal);
            int oldLength = "BT\n/F1 12 Tf\n72 720 Td\n(PLACEHOLDER) Tj\nET\n".Length;
            int newLength = oldLength - "(PLACEHOLDER) Tj".Length + shown.Length;
            changed = changed.Replace($"/Length {oldLength} ", $"/Length {newLength} ", StringComparison.Ordinal);
            string path = Path.Combine(dir, "no-spaces.pdf");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes(changed));

            Assert.Equal("It is late, and the house is quiet", PdfTextExtractor.Extract(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BuildLines_KeepsLetterSpacedWordsWhole()
    {
        // Small caps with extra space between the letters: 0.12 em inside words, 0.37 em between them.
        PdfTextLine line = Assert.Single(PdfLayoutReader.BuildLines(Glyphs("the stoic architect", 0, 700, tracking: 1.2)));
        Assert.Equal("the stoic architect", line.Text);
    }

    [Fact]
    public void BuildLines_ExpandsLigatures_AndDropsDoublePrintedLetters()
    {
        List<PdfGlyph> glyphs = Glyphs("o\uFB03ce", 0, 700);
        glyphs.Insert(1, glyphs[0] with { X = glyphs[0].X + 0.2 });
        Assert.Equal("office", Assert.Single(PdfLayoutReader.BuildLines(glyphs)).Text);
    }

    [Fact]
    public void BuildLines_DotLeadersBecomeContentsEntries()
    {
        var glyphs = new List<PdfGlyph>();
        foreach ((string title, int row) in new[] { ("The city I would not want", 0), ("No ghost", 1), ("Amor fati", 2) })
        {
            List<PdfGlyph> text = Glyphs(title, 0, 700 - row * 14);
            glyphs.AddRange(text);
            double x = text[^1].EndX + 8;
            for (int i = 0; i < 8; i++, x += 8)
            {
                glyphs.Add(new PdfGlyph(".", x, x + 2, 700 - row * 14, Size));
            }

            glyphs.AddRange(Glyphs("12", x + 4, 700 - row * 14));
        }

        List<PdfTextLine> lines = PdfLayoutReader.BuildLines(glyphs);
        Assert.Equal("The city I would not want … 12", lines[0].Text);
        Assert.All(lines, l => Assert.True(l.IsContentsEntry));
    }

    [Fact]
    public void BuildLines_ASingleWideGapBeforeANumber_IsATableRowNotContents()
    {
        List<PdfGlyph> glyphs = Glyphs("Revision", 0, 700);
        glyphs.AddRange(Glyphs("17", 120, 700));
        PdfTextLine line = Assert.Single(PdfLayoutReader.BuildLines(glyphs));
        Assert.Equal("Revision 17", line.Text);
        Assert.False(line.IsContentsEntry);
    }

    [Fact]
    public void ToMarkdown_JoinsLinesAndHyphenatedWords_AndSplitsParagraphsAtTheIndent()
    {
        string markdown = Markdown(Page(
            (0, "The harbour was quiet that evening and the lamp"),
            (0, "above the stairs gave a yellow light to Königs-"),
            (0, "berg, where a well-known man walked past a well-"),
            (0, "known door and looked at his watch before noon."),
            (15, "Then the rain came and everybody went inside")));

        Assert.Equal(
            "The harbour was quiet that evening and the lamp above the stairs gave a yellow light to Königsberg, " +
            "where a well-known man walked past a well-known door and looked at his watch before noon.\n\n" +
            "Then the rain came and everybody went inside",
            markdown);
    }

    [Fact]
    public void ToMarkdown_LargerTextBecomesAHeading()
    {
        List<PdfTextLine> page = PdfLayoutReader.BuildLines(
            Glyphs("Prologue", 0, 740, size: 18)
                .Concat(Glyphs("It is late and the house is quiet tonight.", 0, 700)));
        Assert.Equal("# Prologue\n\nIt is late and the house is quiet tonight.", PdfLayoutReader.ToMarkdown([page]));
    }

    [Fact]
    public void ToMarkdown_DropsRunningHeadsAndPageNumbers_ButKeepsOtherFirstLines()
    {
        var pages = new List<List<PdfTextLine>>();
        for (int i = 1; i <= 4; i++)
        {
            var glyphs = Glyphs("THE STOIC ARCHITECT", 0, 760);
            glyphs.AddRange(Glyphs($"Page {Word(i)} opens with its own first line.", 0, 700));
            glyphs.AddRange(Glyphs("It goes on with a second line of plain text.", 0, 686));
            glyphs.AddRange(Glyphs((i + 10).ToString(), 100, 40));
            pages.Add(PdfLayoutReader.BuildLines(glyphs));
        }

        string markdown = PdfLayoutReader.ToMarkdown(pages);
        Assert.DoesNotContain("ARCHITECT", markdown, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b1[1-4]\b", markdown);
        for (int i = 1; i <= 4; i++)
        {
            Assert.Contains($"Page {Word(i)} opens", markdown, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ToMarkdown_DoesNotDropLines_InAShortDocument()
    {
        List<PdfTextLine> page = PdfLayoutReader.BuildLines(
            Glyphs("INVOICE", 0, 760).Concat(Glyphs("Total amount for the work", 0, 700)));
        Assert.Contains("INVOICE", PdfLayoutReader.ToMarkdown([page, page]), StringComparison.Ordinal);
    }

    private static string Word(int i) => new[] { "zero", "one", "two", "three", "four" }[i];

    private static string Markdown(params List<PdfTextLine>[] pages) => PdfLayoutReader.ToMarkdown(pages);

    private static List<PdfTextLine> Page(params (double Left, string Text)[] lines) =>
        PdfLayoutReader.BuildLines(lines.SelectMany((l, i) => Glyphs(l.Text, l.Left, 700 - i * 14)));

    /// <summary>Glyphs without space characters; a space in the text only moves the pen by a quarter em.</summary>
    private static List<PdfGlyph> Glyphs(string text, double x, double y, double size = Size, double tracking = 0)
    {
        var glyphs = new List<PdfGlyph>();
        foreach (char c in text)
        {
            if (c == ' ')
            {
                x += 0.25 * size;
                continue;
            }

            double width = Advance * size / Size;
            glyphs.Add(new PdfGlyph(c.ToString(), x, x + width, y, size));
            x += width + tracking;
        }

        return glyphs;
    }
}
