using System.IO;

namespace Folio.App.Ingest;

/// <summary>
/// Gates a path, extracts Markdown/plain text, and returns provenance for the UI.
/// Image-only PDFs are OCR'd only when an OCR engine is installed; otherwise they are refused with a reason.
/// For each scanned PDF Folio profiles the file and picks the engine and settings (see OcrPlanner).
/// </summary>
public static class DocumentIngestService
{
    /// <summary>Test hook: replaces the settings-based, per-PDF engine choice.</summary>
    internal static IPdfOcrEngine? OcrEngineOverride { get; set; }

    public static Task<DocumentIngestResult> IngestAsync(
        string path,
        CancellationToken cancellationToken = default) =>
        IngestAsync(path, ocr: null, cancellationToken);

    public static Task<DocumentIngestResult> IngestAsync(
        string path,
        IPdfOcrEngine? ocr,
        CancellationToken cancellationToken = default) =>
        IngestAsync(path, ocr, progress: null, cancellationToken);

    /// <summary>Import with progress reports (checking, analysing, the OCR engine's own steps).</summary>
    public static Task<DocumentIngestResult> IngestAsync(
        string path,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken = default) =>
        IngestAsync(path, ocr: null, progress, cancellationToken);

    public static async Task<DocumentIngestResult> IngestAsync(
        string path,
        IPdfOcrEngine? ocr,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        string fileName = Path.GetFileName(path);
        progress?.Report(new ImportProgress($"Checking {fileName}…"));
        SourceKind kind = DocumentCapabilityGate.Classify(path);

        CapabilityCheckResult gate = await DocumentCapabilityGate.CheckAsync(path, cancellationToken);
        string? ocrNote = null;
        string? workDirToCleanUp = null;
        string textPath = path;
        string? ocrMarkdown = null;
        ImportedAssets? assets = null;

        try
        {
            if (!gate.Capable)
            {
                if (kind == SourceKind.Pdf &&
                    string.Equals(gate.Message, DocumentCapabilityGate.PdfNoTextLayerMessage, StringComparison.Ordinal))
                {
                    progress?.Report(new ImportProgress("This PDF is a scan. Analysing it to choose the best OCR settings…"));
                    (IPdfOcrEngine engine, string? planSummary) = await Task.Run(() => ResolveEngine(path, ocr), cancellationToken);
                    if (engine is IOcrProgressSource source)
                    {
                        source.Progress = progress;
                    }
                    if (!engine.IsAvailable)
                    {
                        return DocumentIngestResult.Fail(gate.SourceKind, gate.Message, fileName);
                    }

                    OcrOutcome outcome = await engine.OcrAsync(path, cancellationToken);
                    workDirToCleanUp = outcome.WorkDirectory
                                       ?? (outcome.OutputPdfPath is null ? null : Path.GetDirectoryName(outcome.OutputPdfPath));
                    if (!outcome.Success)
                    {
                        return DocumentIngestResult.Fail(
                            SourceKind.Pdf,
                            $"This PDF has no text layer and OCR did not succeed. {outcome.Error}",
                            fileName);
                    }

                    string used = outcome.EngineName ?? engine.Name;
                    ocrNote = BuildNote(used, planSummary);

                    if (outcome.OutputMarkdownPath is not null)
                    {
                        string raw = await File.ReadAllTextAsync(outcome.OutputMarkdownPath, cancellationToken);
                        if (outcome.ImagesDirectory is not null)
                        {
                            // Figures cropped from the scan: keep their links, and move the files out of the
                            // temp folder (cleaned below) to a folder that lives until the text is saved.
                            assets = MoveAssets(outcome.ImagesDirectory, path);
                            ocrMarkdown = assets is null
                                ? MarkerEngine.CleanMarkdown(raw)
                                : raw.Replace(
                                    $"]({OllamaVisionEngine.ImagesFolder}/",
                                    $"]({assets.FolderName}/",
                                    StringComparison.Ordinal);
                        }
                        else
                        {
                            ocrMarkdown = MarkerEngine.CleanMarkdown(raw);
                        }
                    }
                    else if (outcome.OutputPdfPath is not null)
                    {
                        textPath = outcome.OutputPdfPath;
                    }
                    else
                    {
                        return DocumentIngestResult.Fail(
                            SourceKind.Pdf,
                            "This PDF has no text layer and OCR produced no output.",
                            fileName);
                    }
                }
                else
                {
                    return DocumentIngestResult.Fail(gate.SourceKind, gate.Message, fileName);
                }
            }

            progress?.Report(new ImportProgress("Reading the recognised text…"));
            string markdown = ocrMarkdown ?? kind switch
            {
                SourceKind.Markdown => await MarkdownFileReader.ReadAsync(path, cancellationToken),
                SourceKind.Docx => await DocxTextExtractor.ExtractAsync(path, cancellationToken),
                SourceKind.Pdf => await Task.Run(() => PdfTextExtractor.Extract(textPath), cancellationToken),
                _ => throw new InvalidOperationException($"Unexpected source kind: {kind}"),
            };

            if (kind == SourceKind.Pdf &&
                PdfTextExtractor.CountNonWhitespace(markdown) < DocumentCapabilityGate.MinimumPdfNonWhitespaceChars)
            {
                return DocumentIngestResult.Fail(
                    SourceKind.Pdf,
                    ocrNote is null
                        ? DocumentCapabilityGate.PdfNoTextLayerMessage
                        : "OCR ran but found almost no text. The scan may be too faint or the language setting " +
                          "(Settings OcrLanguages, default nld+eng) may be wrong.",
                    fileName);
            }

            if (string.IsNullOrWhiteSpace(markdown))
            {
                return DocumentIngestResult.Fail(
                    kind,
                    "No text could be extracted from this document.",
                    fileName);
            }

            if (ocrNote is not null)
            {
                markdown = ocrNote + "\n\n" + markdown;
            }

            return DocumentIngestResult.Ok(markdown, fileName, kind) with { Assets = assets };
        }
        catch (MarkdownFileReader.NotMarkdownFileException ex)
        {
            return DocumentIngestResult.Fail(SourceKind.Markdown, ex.Message, fileName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DocumentIngestResult.Fail(kind, $"Import failed:\n{ex.Message}", fileName);
        }
        finally
        {
            CleanupDirectory(workDirToCleanUp);
        }
    }

    /// <summary>Moves cropped figures to their own import folder. Returns null if that fails (text still imports).</summary>
    private static ImportedAssets? MoveAssets(string imagesDirectory, string sourcePath)
    {
        try
        {
            ImportedAssets.CleanOld();
            string root = ImportedAssets.NewImportRoot();
            string folder = ImportedAssets.SafeFolderName(Path.GetFileNameWithoutExtension(sourcePath));
            var assets = new ImportedAssets(root, folder);
            assets.CopyFrom(imagesDirectory);
            return assets;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildNote(string engineName, string? planSummary)
    {
        string detail = string.IsNullOrWhiteSpace(planSummary)
            ? string.Empty
            : " Settings chosen for this PDF: " + planSummary.Replace("--", "-");
        return $"<!-- Text recognised with {engineName} (OCR).{detail} " +
               "Check names, numbers, and tables against the original. -->";
    }

    /// <summary>An explicit or test-supplied engine wins; otherwise profile the PDF and plan.</summary>
    private static (IPdfOcrEngine Engine, string? PlanSummary) ResolveEngine(string path, IPdfOcrEngine? explicitEngine)
    {
        if (explicitEngine is not null)
        {
            return (explicitEngine, null);
        }

        if (OcrEngineOverride is not null)
        {
            return (OcrEngineOverride, null);
        }

        try
        {
            AppSettings settings = AppSettings.Load();
            PdfProfile profile = PdfProfiler.Analyze(path);
            bool markerAvailable = MarkerEngine.FromSettings(settings).IsAvailable;
            bool gpu = markerAvailable && OcrPlanner.DetectGpu();
            bool ollama = OcrEngineFactory.Normalize(settings.OcrEngine) != OcrEngineFactory.OcrMyPdf &&
                          OllamaVisionEngine.FromSettings(settings).IsAvailable;
            OcrPlan plan = OcrPlanner.Plan(profile, settings.OcrEngine, markerAvailable, gpu, ollama);
            return (OcrEngineFactory.Create(settings, plan), plan.Summary);
        }
        catch
        {
            return (new NoOcrEngine(), null);
        }
    }

    private static void CleanupDirectory(string? dir)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup is best effort.
        }
    }

    public static bool IsImportableExtension(string path)
    {
        SourceKind kind = DocumentCapabilityGate.Classify(path);
        return kind is SourceKind.Docx or SourceKind.Pdf;
    }
}
