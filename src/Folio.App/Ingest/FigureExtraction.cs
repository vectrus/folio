using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Folio.App.Ingest;

/// <summary>A figure the vision model found on a page, in the pixel space of the image it was shown.</summary>
public sealed record FigureBox(int X1, int Y1, int X2, int Y2, string Caption);

/// <summary>Pure helpers that turn model answers into figure boxes and place images into recognised text.</summary>
public static class FigureExtraction
{
    public const string Marker = "[FIGURE]";

    internal const string DetectionPrompt =
        "List every photograph, drawing, diagram, chart, map or other illustration on this page. Do not include " +
        "ordinary text paragraphs, page numbers, rules, or decorative lines. Reply with ONLY a JSON array. Each item " +
        "must look like {\"bbox_2d\": [x1, y1, x2, y2], \"caption\": \"the caption printed with it, or empty\"}. " +
        "Coordinates are pixels in this image (x to the right, y downwards) and the box must enclose the whole " +
        "illustration but not the caption text. If the page has no illustrations reply with [].";

    /// <summary>Ignore boxes smaller than this share of the page (icons, bullets, specks).</summary>
    internal const double MinAreaShare = 0.015;

    private static readonly Regex MarkerPattern = new(
        @"!?\[FIGURE\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ManyBlankLines = new(@"(\r?\n){3,}", RegexOptions.Compiled);

    /// <summary>
    /// Reads the model's JSON (tolerating code fences and chatter) and returns valid boxes sorted top to bottom.
    /// Returns null when no JSON array could be read at all, an empty list when the page has no figures.
    /// <paramref name="rejected"/> counts boxes that were present but unusable.
    /// </summary>
    public static IReadOnlyList<FigureBox>? ParseBoxes(string answer, int width, int height, out int rejected)
    {
        rejected = 0;
        if (string.IsNullOrWhiteSpace(answer) || width <= 0 || height <= 0)
        {
            return null;
        }

        int start = answer.IndexOf('[', StringComparison.Ordinal);
        int end = answer.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(answer[start..(end + 1)]);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var boxes = new List<FigureBox>();
            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !TryReadBox(item, out double[] b))
                {
                    rejected++;
                    continue;
                }

                int x1 = (int)Math.Round(Math.Clamp(Math.Min(b[0], b[2]), 0, width));
                int x2 = (int)Math.Round(Math.Clamp(Math.Max(b[0], b[2]), 0, width));
                int y1 = (int)Math.Round(Math.Clamp(Math.Min(b[1], b[3]), 0, height));
                int y2 = (int)Math.Round(Math.Clamp(Math.Max(b[1], b[3]), 0, height));
                double share = (double)(x2 - x1) * (y2 - y1) / ((double)width * height);
                if (x2 - x1 < 8 || y2 - y1 < 8 || share < MinAreaShare)
                {
                    rejected++;
                    continue;
                }

                string caption = item.TryGetProperty("caption", out JsonElement c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString() ?? string.Empty
                    : string.Empty;
                boxes.Add(new FigureBox(x1, y1, x2, y2, caption));
            }

            return boxes.OrderBy(f => f.Y1).ThenBy(f => f.X1).ToList();
        }
    }

    private static bool TryReadBox(JsonElement item, out double[] box)
    {
        box = new double[4];
        foreach (string name in new[] { "bbox_2d", "bbox", "box" })
        {
            if (item.TryGetProperty(name, out JsonElement arr) &&
                arr.ValueKind == JsonValueKind.Array &&
                arr.GetArrayLength() == 4)
            {
                int i = 0;
                foreach (JsonElement n in arr.EnumerateArray())
                {
                    if (n.ValueKind != JsonValueKind.Number)
                    {
                        return false;
                    }

                    box[i++] = n.GetDouble();
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>Scales a box from the detection image to the master page image and pads it a little.</summary>
    public static (int X, int Y, int W, int H) ToMasterRect(
        FigureBox box,
        int detWidth,
        int detHeight,
        int masterWidth,
        int masterHeight,
        double padShare = 0.006)
    {
        double sx = (double)masterWidth / detWidth;
        double sy = (double)masterHeight / detHeight;
        int padX = (int)Math.Round(masterWidth * padShare);
        int padY = (int)Math.Round(masterHeight * padShare);
        int x1 = Math.Max(0, (int)Math.Round(box.X1 * sx) - padX);
        int y1 = Math.Max(0, (int)Math.Round(box.Y1 * sy) - padY);
        int x2 = Math.Min(masterWidth, (int)Math.Round(box.X2 * sx) + padX);
        int y2 = Math.Min(masterHeight, (int)Math.Round(box.Y2 * sy) + padY);
        return (x1, y1, x2 - x1, y2 - y1);
    }

    /// <summary>
    /// Replaces each [FIGURE] marker, in order, by one image line. Images without a marker follow the text; markers
    /// without an image are removed.
    /// </summary>
    public static string Insert(string text, IReadOnlyList<string> imageMarkdown)
    {
        int used = 0;
        string result = MarkerPattern.Replace(text ?? string.Empty, _ =>
            used < imageMarkdown.Count ? "\n\n" + imageMarkdown[used++] + "\n\n" : string.Empty);

        if (used < imageMarkdown.Count)
        {
            result = result.TrimEnd() + "\n\n" + string.Join("\n\n", imageMarkdown.Skip(used));
        }

        return ManyBlankLines.Replace(result, "\n\n").Trim();
    }

    public static int CountMarkers(string text) => MarkerPattern.Matches(text ?? string.Empty).Count;

    /// <summary>Alt text must stay on one line and contain no brackets.</summary>
    public static string SafeAlt(string? caption, string fallback)
    {
        string alt = Regex.Replace(caption ?? string.Empty, @"[\[\]\r\n]+", " ").Trim();
        alt = Regex.Replace(alt, @"\s{2,}", " ");
        if (alt.Length > 140)
        {
            alt = alt[..140].TrimEnd();
        }

        return alt.Length == 0 ? fallback : alt;
    }
}

/// <summary>PNG loading, scaling and cropping with WPF's imaging (no extra packages). Returns null on any failure.</summary>
internal static class PageImages
{
    public static (int Width, int Height)? Size(string path)
    {
        BitmapSource? bmp = Load(path);
        return bmp is null ? null : (bmp.PixelWidth, bmp.PixelHeight);
    }

    /// <summary>Scales so the longer side is about <paramref name="longEdge"/>; sides are rounded to multiples of <paramref name="snap"/>.</summary>
    public static (byte[] Png, int Width, int Height)? Scale(string path, int longEdge, int snap = 1)
    {
        BitmapSource? bmp = Load(path);
        if (bmp is null)
        {
            return null;
        }

        double scale = (double)longEdge / Math.Max(bmp.PixelWidth, bmp.PixelHeight);
        int w = Snap((int)Math.Round(bmp.PixelWidth * scale), snap);
        int h = Snap((int)Math.Round(bmp.PixelHeight * scale), snap);
        try
        {
            var scaled = new TransformedBitmap(bmp, new ScaleTransform((double)w / bmp.PixelWidth, (double)h / bmp.PixelHeight));
            return (Encode(scaled), w, h);
        }
        catch
        {
            return null;
        }
    }

    public static byte[]? Crop(string path, int x, int y, int width, int height)
    {
        BitmapSource? bmp = Load(path);
        if (bmp is null || width <= 0 || height <= 0 ||
            x < 0 || y < 0 || x + width > bmp.PixelWidth || y + height > bmp.PixelHeight)
        {
            return null;
        }

        try
        {
            return Encode(new CroppedBitmap(bmp, new System.Windows.Int32Rect(x, y, width, height)));
        }
        catch
        {
            return null;
        }
    }

    private static int Snap(int value, int snap) => snap <= 1 ? Math.Max(1, value) : Math.Max(snap, (int)Math.Round((double)value / snap) * snap);

    private static BitmapSource? Load(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(Path.GetFullPath(path));
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] Encode(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
