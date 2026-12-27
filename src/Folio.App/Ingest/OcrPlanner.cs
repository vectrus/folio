using System.Diagnostics;
using System.IO;
using UglyToad.PdfPig;

namespace Folio.App.Ingest;

/// <summary>What the profiler learned about a PDF (sampled from the first pages).</summary>
public sealed record PdfProfile(
    int PageCount,
    int SampledPages,
    int PagesWithText,
    int PagesWithImages,
    double? MedianImageDpi,
    int RotatedPages,
    int LandscapePages)
{
    public static PdfProfile Unknown { get; } = new(0, 0, 0, 0, null, 0, 0);

    public bool IsMixed => PagesWithText > 0 && PagesWithImages > 0;
}

/// <summary>The OCRmyPDF knobs chosen for one PDF.</summary>
public sealed record OcrmypdfOptions(int Oversample = 300, bool Deskew = true, bool RotatePages = true);

/// <summary>Everything chosen for one PDF, with the reasons in plain language.</summary>
public sealed record OcrPlan(
    string PreferredEngine,
    OcrmypdfOptions Ocrmypdf,
    IReadOnlyList<string> Reasons)
{
    public string Summary => string.Join(" ", Reasons);
}

public static class PdfProfiler
{
    private const int MaxSampledPages = 12;

    /// <summary>Cheap look at the PDF with the text-layer library. Never throws; returns Unknown on failure.</summary>
    public static PdfProfile Analyze(string path)
    {
        try
        {
            using var document = PdfDocument.Open(path, new ParsingOptions { SkipMissingFonts = true });
            int total = document.NumberOfPages;
            int sampled = 0, withText = 0, withImages = 0, rotated = 0, landscape = 0;
            var dpis = new List<double>();

            // Sample evenly so a long book is judged by more than its cover.
            int step = Math.Max(1, total / MaxSampledPages);
            for (int number = 1; number <= total && sampled < MaxSampledPages; number += step)
            {
                var page = document.GetPage(number);
                sampled++;

                if (PdfTextExtractor.CountNonWhitespace(page.Text ?? string.Empty) >= 20)
                {
                    withText++;
                }

                if (page.Rotation.Value != 0)
                {
                    rotated++;
                }

                if (page.Width > page.Height)
                {
                    landscape++;
                }

                bool hasImage = false;
                foreach (var image in page.GetImages())
                {
                    hasImage = true;
                    double widthPoints = image.Bounds.Width;
                    if (widthPoints > 100 && image.WidthInSamples > 0)
                    {
                        dpis.Add(image.WidthInSamples / (widthPoints / 72.0));
                    }
                }

                if (hasImage)
                {
                    withImages++;
                }
            }

            double? median = null;
            if (dpis.Count > 0)
            {
                dpis.Sort();
                median = dpis[dpis.Count / 2];
            }

            return new PdfProfile(total, sampled, withText, withImages, median, rotated, landscape);
        }
        catch
        {
            return PdfProfile.Unknown;
        }
    }
}

/// <summary>
/// Chooses the OCR engine and settings for one PDF from its profile. These are heuristics, not guarantees;
/// the reasons are written into the imported text so you can see what was chosen and why.
/// </summary>
public static class OcrPlanner
{
    /// <summary>Marker on CPU is slow; above this many pages it is only chosen when a GPU is present.</summary>
    internal const int MarkerCpuPageLimit = 40;

    /// <summary>A vision model needs tens of seconds per page; longer documents go to a faster engine in auto mode.</summary>
    internal const int OllamaPageLimit = 30;

    internal const double LowDpi = 200;

    public static OcrPlan Plan(
        PdfProfile profile,
        string enginePreference,
        bool markerAvailable,
        bool gpuAvailable,
        bool ollamaAvailable = false)
    {
        var reasons = new List<string>();
        string preference = OcrEngineFactory.Normalize(enginePreference);

        // ---- OCRmyPDF settings ----
        int oversample = 300;
        if (profile.MedianImageDpi is double dpi)
        {
            if (dpi >= 300)
            {
                oversample = 0;
                reasons.Add($"Scan is about {dpi:0} dpi, so no resampling is needed.");
            }
            else
            {
                reasons.Add($"Scan is about {dpi:0} dpi; resampling to 300 dpi for Tesseract.");
            }
        }
        else
        {
            reasons.Add("Scan resolution unknown; resampling to 300 dpi.");
        }

        bool bigJob = profile.PageCount > 200;
        bool deskew = !(bigJob && (profile.MedianImageDpi ?? 0) >= 300);
        if (!deskew)
        {
            reasons.Add("Large clean scan; skipping straightening for speed.");
        }

        bool rotate = true;
        if (profile.RotatedPages > 0 || profile.LandscapePages > 0)
        {
            reasons.Add("Some pages are rotated or landscape; auto-rotating them.");
        }

        if (profile.IsMixed)
        {
            reasons.Add("Mixed document: pages that already have text are left untouched.");
        }

        // ---- Engine ----
        string engine = "ocrmypdf";
        if (preference == OcrEngineFactory.OcrMyPdf)
        {
            reasons.Add("Engine: OCRmyPDF/Tesseract (your setting).");
        }
        else if (ollamaAvailable &&
                 (preference == OcrEngineFactory.Ollama ||
                  (preference == OcrEngineFactory.Auto && profile.PageCount <= OllamaPageLimit)))
        {
            engine = "ollama";
            reasons.Add(preference == OcrEngineFactory.Ollama
                ? "Engine: local Ollama vision model (your setting), falling back to OCRmyPDF if it fails."
                : "Engine: local Ollama vision model on your GPU (reads layout and tables); falling back to OCRmyPDF if it fails.");
        }
        else if (!markerAvailable)
        {
            if (preference == OcrEngineFactory.Ollama)
            {
                reasons.Add("The Ollama vision model is not available (is Ollama running and the model pulled?).");
            }

            reasons.Add("Engine: OCRmyPDF/Tesseract (Marker is not installed).");
        }
        else if (preference == OcrEngineFactory.Marker)
        {
            engine = "marker";
            reasons.Add("Engine: Marker (your setting), falling back to OCRmyPDF if it fails.");
        }
        else if (profile.PageCount > MarkerCpuPageLimit && !gpuAvailable)
        {
            reasons.Add($"Engine: OCRmyPDF/Tesseract ({profile.PageCount} pages is slow for Marker without a GPU).");
        }
        else
        {
            engine = "marker";
            reasons.Add(profile.MedianImageDpi is double d && d < LowDpi
                ? "Engine: Marker (low-resolution scan; layout-aware models cope better)."
                : "Engine: Marker for layout, columns, and tables, falling back to OCRmyPDF if it fails.");
        }

        return new OcrPlan(engine, new OcrmypdfOptions(oversample, deskew, rotate), reasons);
    }

    /// <summary>True when an NVIDIA GPU driver tool is on PATH (a good sign that Marker will be fast).</summary>
    public static bool DetectGpu()
    {
        try
        {
            string? exe = ToolLocator.Find(null, string.Empty, "nvidia-smi");
            if (exe is null)
            {
                return false;
            }

            using var process = Process.Start(new ProcessStartInfo(exe, "-L")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            if (process is null)
            {
                return false;
            }

            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5_000);
            return output.Contains("GPU", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
