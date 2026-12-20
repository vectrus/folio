using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class FigureExtractionTests
{
    private static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Folio.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---- Parsing ----

    [Fact]
    public void ParseBoxes_ReadsFencedJson_SortsTopToBottom_AndKeepsCaption()
    {
        const string answer = """
            Here you go:
            ```json
            [{"bbox_2d":[100,500,600,800],"caption":"Lower"},{"bbox_2d":[100,100,600,300],"caption":"Upper"}]
            ```
            """;

        IReadOnlyList<FigureBox>? boxes = FigureExtraction.ParseBoxes(answer, 784, 1008, out int rejected);

        Assert.NotNull(boxes);
        Assert.Equal(0, rejected);
        Assert.Equal(new[] { "Upper", "Lower" }, boxes!.Select(b => b.Caption));
    }

    [Fact]
    public void ParseBoxes_EmptyArray_MeansNoFigures_GarbageMeansUnknown()
    {
        Assert.Empty(FigureExtraction.ParseBoxes("[]", 784, 1008, out _)!);
        Assert.Null(FigureExtraction.ParseBoxes("There are no figures.", 784, 1008, out _));
        Assert.Null(FigureExtraction.ParseBoxes("[{broken", 784, 1008, out _));
    }

    [Fact]
    public void ParseBoxes_RejectsTinyAndMalformedBoxes_AndClampsToImage()
    {
        const string answer = """
            [{"bbox_2d":[10,10,40,40]},
             {"bbox_2d":[1,2,3]},
             {"nothing":true},
             {"bbox_2d":[-50,-20,900,1200],"caption":"Whole page"}]
            """;

        IReadOnlyList<FigureBox> boxes = FigureExtraction.ParseBoxes(answer, 784, 1008, out int rejected)!;

        Assert.Equal(3, rejected);
        FigureBox only = Assert.Single(boxes);
        Assert.Equal((0, 0, 784, 1008), (only.X1, only.Y1, only.X2, only.Y2));
    }

    [Fact]
    public void ToMasterRect_ScalesAndPads_WithinTheImage()
    {
        var box = new FigureBox(100, 200, 400, 500, string.Empty);

        var rect = FigureExtraction.ToMasterRect(box, 784, 1008, 1700, 2200, padShare: 0);
        Assert.Equal((217, 437, 650, 654), (rect.X, rect.Y, rect.W, rect.H));

        var edge = FigureExtraction.ToMasterRect(new FigureBox(0, 0, 784, 1008, string.Empty), 784, 1008, 1700, 2200);
        Assert.Equal((0, 0, 1700, 2200), (edge.X, edge.Y, edge.W, edge.H));
    }

    // ---- Placing images in the text ----

    [Fact]
    public void Insert_PlacesImagesAtMarkers_InOrder()
    {
        string result = FigureExtraction.Insert(
            "Intro\n\n[FIGURE]\n\nMiddle\n\n[FIGURE]\n\nEnd",
            new[] { "![a](images/1.png)", "![b](images/2.png)" });

        Assert.Equal("Intro\n\n![a](images/1.png)\n\nMiddle\n\n![b](images/2.png)\n\nEnd", result);
    }

    [Fact]
    public void Insert_AppendsUnplacedImages_AndDropsUnusedMarkers()
    {
        Assert.Equal(
            "Text\n\n![a](images/1.png)",
            FigureExtraction.Insert("Text", new[] { "![a](images/1.png)" }));
        Assert.Equal("Text\n\nMore", FigureExtraction.Insert("Text\n\n[FIGURE]\n\nMore", Array.Empty<string>()));
    }

    [Fact]
    public void Insert_RemovesTheBangTheModelPutsInFrontOfTheMarker() =>
        Assert.DoesNotContain("!\n", FigureExtraction.Insert("A\n\n![FIGURE]\n\nB", Array.Empty<string>()), StringComparison.Ordinal);

    [Fact]
    public void SafeAlt_KeepsOneLine_NoBrackets_AndFallsBack()
    {
        Assert.Equal("Figure 2 : a b", FigureExtraction.SafeAlt("Figure [2]:\n a   b", "x"));
        Assert.Equal("fallback", FigureExtraction.SafeAlt("  ", "fallback"));
        Assert.True(FigureExtraction.SafeAlt(new string('a', 400), "x").Length <= 140);
    }

    // ---- Images ----

    private static string WritePng(string dir, int width, int height)
    {
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (byte)(i % 251);
        }

        BitmapSource source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        string path = Path.Combine(dir, "page.png");
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    [Fact]
    public void PageImages_ScalesToSnappedSize_AndCrops()
    {
        string dir = NewDir();
        try
        {
            string png = WritePng(dir, 1700, 2200);

            var scaled = PageImages.Scale(png, 1008, 28);
            Assert.NotNull(scaled);
            Assert.Equal(1008, scaled!.Value.Height);
            Assert.Equal(0, scaled.Value.Width % 28);
            Assert.Equal(0, scaled.Value.Height % 28);

            byte[]? crop = PageImages.Crop(png, 100, 200, 300, 400);
            Assert.NotNull(crop);
            string cropPath = Path.Combine(dir, "crop.png");
            File.WriteAllBytes(cropPath, crop!);
            Assert.Equal((300, 400), PageImages.Size(cropPath));

            Assert.Null(PageImages.Crop(png, 1600, 2100, 300, 400)); // outside the image
            Assert.Null(PageImages.Scale(Path.Combine(dir, "missing.png"), 100));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- Saving the images with the text ----

    [Fact]
    public void ImportedAssets_CopyForSave_CopiesImagesAndRewritesLinks()
    {
        string dir = NewDir();
        try
        {
            var assets = new ImportedAssets(Path.Combine(dir, "import"), "My_Book_images");
            Directory.CreateDirectory(assets.FolderPath);
            File.WriteAllText(Path.Combine(assets.FolderPath, "p001-fig1.png"), "png");

            string saveDir = Path.Combine(dir, "saved");
            Directory.CreateDirectory(saveDir);
            string md = "Text\n\n![x](My_Book_images/p001-fig1.png)\n";

            string rewritten = assets.CopyForSave(md, Path.Combine(saveDir, "Chapter 3.md"));

            Assert.Contains("](Chapter_3_images/p001-fig1.png)", rewritten, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(saveDir, "Chapter_3_images", "p001-fig1.png")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Mijn boek (2e druk)", "Mijn_boek_2e_druk_images")]
    [InlineData("", "import_images")]
    [InlineData("a/b:c", "a_b_c_images")]
    public void ImportedAssets_FolderNames_AreSafeForLinks(string name, string expected) =>
        Assert.Equal(expected, ImportedAssets.SafeFolderName(name));

    // ---- Ingest keeps the figures ----

    private sealed class FigureEngine(string md, string images, string work) : IPdfOcrEngine
    {
        public bool IsAvailable => true;

        public string Name => "Fake";

        public Task<OcrOutcome> OcrAsync(string pdfPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OcrOutcome(true, null, null, md, work, "Fake", images));
    }

    [Fact]
    public async Task Ingest_KeepsFigureLinks_AndMovesImagesOutOfTheTempFolder()
    {
        string dir = NewDir();
        try
        {
            string scan = FixtureFactory.CreateEmptyTextPdf(dir, "My Book.pdf");
            string work = Path.Combine(dir, "work");
            string images = Path.Combine(work, "images");
            Directory.CreateDirectory(images);
            File.WriteAllText(Path.Combine(images, "p001-fig1.png"), "png");
            string md = Path.Combine(work, "ocr.md");
            File.WriteAllText(
                md,
                "Some recognised text that is long enough to pass.\n\n![Fig](images/p001-fig1.png)\n");

            DocumentIngestResult result =
                await DocumentIngestService.IngestAsync(scan, new FigureEngine(md, images, work));

            Assert.True(result.Success, result.ErrorMessage);
            Assert.NotNull(result.Assets);
            Assert.Equal("My_Book_images", result.Assets!.FolderName);
            Assert.Contains("](My_Book_images/p001-fig1.png)", result.Markdown, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(result.Assets.FolderPath, "p001-fig1.png")));
            Assert.False(Directory.Exists(work), "temp work folder should be cleaned");

            Directory.Delete(result.Assets.Root, recursive: true);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
