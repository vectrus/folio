using System.Diagnostics;
using System.IO;
using System.Text;

namespace Folio.App;

public sealed record PandocConvertResult(bool Success, string? OutputPath, string? ErrorMessage, string? EngineUsed = null);

/// <summary>
/// Invokes the system Pandoc binary to convert Markdown to other formats.
/// PDF prefers a LaTeX engine when installed; otherwise falls back to Edge print-to-PDF.
/// </summary>
public static class PandocConverter
{
    public const string LatexWindowsDownloadUrl = "https://miktex.org/download";

    public static readonly string[] SupportedFormats =
    [
        "docx", "pdf", "html", "odt", "rtf", "tex", "epub",
    ];

    private static readonly string[] LatexPdfEngines =
    [
        "pdflatex", "xelatex", "lualatex",
    ];

    public static bool IsAvailable()
    {
        try
        {
            using var process = StartPandoc(["--version"]);
            process.WaitForExit(5000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Converts an input document (e.g. DOCX) to Markdown via Pandoc.
    /// </summary>
    public static async Task<(bool Success, string? Markdown, string? ErrorMessage)> ConvertFileToMarkdownAsync(
        string inputPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        {
            return (false, null, "Input file not found.");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "Folio", "ingest-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(tempDir);
            string tempOutput = Path.Combine(tempDir, "output.md");

            var args = new List<string>
            {
                inputPath,
                "-t", "markdown",
                "-o", tempOutput,
                "--wrap=preserve",
                "--markdown-headings=atx",
            };

            // The sandbox keeps Pandoc from reading other files that a document names.
            var (exitCode, stdout, stderr) = await RunAsync("pandoc", ["--sandbox", .. args], cancellationToken);
            if (exitCode != 0 && stderr.Contains("--sandbox", StringComparison.Ordinal))
            {
                return (false, null, "This Pandoc is too old to open files safely. Install version 2.15 or newer.");
            }

            if (exitCode != 0)
            {
                string detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                if (string.IsNullOrWhiteSpace(detail))
                {
                    detail = $"Pandoc exited with code {exitCode}.";
                }

                return (false, null, detail.Trim());
            }

            if (!File.Exists(tempOutput))
            {
                return (false, null, "Pandoc finished but the Markdown output was not created.");
            }

            string markdown = await File.ReadAllTextAsync(tempOutput, cancellationToken);
            return (true, markdown, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    public static string? FindAvailableLatexEngine()
    {
        foreach (string engine in LatexPdfEngines)
        {
            if (CommandExists(engine))
            {
                return engine;
            }
        }

        return null;
    }

    public static async Task<PandocConvertResult> ConvertAsync(
        string markdown,
        string outputPath,
        string outputFormat,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputFormat))
        {
            return new PandocConvertResult(false, null, "Output format is required.");
        }

        outputFormat = outputFormat.Trim().TrimStart('.').ToLowerInvariant();

        string tempDir = Path.Combine(Path.GetTempPath(), "Folio", "convert-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(tempDir);
            string tempInput = Path.Combine(tempDir, "input.md");

            string preprocessed = MarkdownListPreprocessor.Preprocess(markdown ?? string.Empty);
            await File.WriteAllTextAsync(tempInput, preprocessed, new UTF8Encoding(false), cancellationToken);

            string? outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            if (outputFormat == "pdf")
            {
                return await ConvertPdfAsync(tempInput, tempDir, outputPath, cancellationToken);
            }

            return await RunPandocToFileAsync(
                tempInput,
                outputPath,
                outputFormat,
                extraArgs: null,
                engineLabel: "pandoc",
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new PandocConvertResult(false, null, ex.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    private static async Task<PandocConvertResult> ConvertPdfAsync(
        string tempInput,
        string tempDir,
        string outputPath,
        CancellationToken cancellationToken)
    {
        string? latexEngine = FindAvailableLatexEngine();
        if (latexEngine is not null)
        {
            var latexResult = await RunPandocToFileAsync(
                tempInput,
                outputPath,
                "pdf",
                extraArgs: ["--pdf-engine", latexEngine, "--pdf-engine-opt", "-no-shell-escape"],
                engineLabel: latexEngine,
                cancellationToken);

            if (latexResult.Success)
            {
                return latexResult;
            }

            // Fall through to Edge if LaTeX was found but failed.
        }

        string? edgePath = FindEdgePath();
        if (edgePath is null)
        {
            string latexHint = latexEngine is null
                ? $"No LaTeX PDF engine (pdflatex/xelatex/lualatex) and no Microsoft Edge were found.\n\nInstall MiKTeX for LaTeX PDF quality:\n{LatexWindowsDownloadUrl}\n\nOr export to DOCX/HTML instead."
                : $"LaTeX PDF failed and Microsoft Edge was not found for the HTML→PDF fallback.\n\nMiKTeX (LaTeX):\n{LatexWindowsDownloadUrl}";

            return new PandocConvertResult(false, null, latexHint);
        }

        string tempHtml = Path.Combine(tempDir, "print.html");
        string policy = Path.Combine(tempDir, "policy.html");
        await File.WriteAllTextAsync(policy, PrintPolicy, new UTF8Encoding(false), cancellationToken);
        var htmlResult = await RunPandocToFileAsync(
            tempInput,
            tempHtml,
            "html",
            extraArgs: ["--standalone", "--metadata", "title=Folio", "--include-in-header", policy],
            engineLabel: "pandoc+html",
            cancellationToken);

        if (!htmlResult.Success)
        {
            return new PandocConvertResult(
                false,
                null,
                $"PDF fallback could not build HTML:\n{htmlResult.ErrorMessage}\n\nFor LaTeX PDF install MiKTeX:\n{LatexWindowsDownloadUrl}");
        }

        if (File.Exists(outputPath))
        {
            try { File.Delete(outputPath); } catch { /* overwrite below */ }
        }

        var edgeArgs = new List<string>
        {
            "--headless",
            "--disable-gpu",
            "--no-pdf-header-footer",
            $"--print-to-pdf={outputPath}",
            tempHtml,
        };

        try
        {
            var (_, _, stderr) = await RunAsync(edgePath, edgeArgs, cancellationToken);

            // Edge sometimes finishes writing slightly after exit.
            for (int i = 0; i < 20 && !File.Exists(outputPath); i++)
            {
                await Task.Delay(100, cancellationToken);
            }

            if (!File.Exists(outputPath))
            {
                string detail = string.IsNullOrWhiteSpace(stderr)
                    ? "Edge did not create the PDF."
                    : stderr.Trim();
                return new PandocConvertResult(
                    false,
                    null,
                    $"{detail}\n\nFor higher-quality LaTeX PDFs install MiKTeX:\n{LatexWindowsDownloadUrl}");
            }

            string note = latexEngine is null
                ? "edge (install MiKTeX for LaTeX quality: " + LatexWindowsDownloadUrl + ")"
                : "edge-fallback";

            return new PandocConvertResult(true, outputPath, null, note);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new PandocConvertResult(
                false,
                null,
                $"{ex.Message}\n\nFor LaTeX PDF install MiKTeX:\n{LatexWindowsDownloadUrl}");
        }
    }

    private static async Task<PandocConvertResult> RunPandocToFileAsync(
        string inputPath,
        string outputPath,
        string outputFormat,
        IEnumerable<string>? extraArgs,
        string engineLabel,
        CancellationToken cancellationToken)
    {
        var args = new List<string>
        {
            inputPath,
            // Raw TeX in an imported text could read files from this computer into the result.
            "-f", outputFormat is "pdf" or "tex" ? "markdown-raw_tex" : "markdown",
            "-t", outputFormat == "tex" ? "latex" : outputFormat,
            "-o", outputPath,
            "--wrap=preserve",
            "--markdown-headings=atx",
        };

        if (extraArgs is not null)
        {
            args.AddRange(extraArgs);
        }

        var (exitCode, stdout, stderr) = await RunAsync("pandoc", args, cancellationToken);
        if (exitCode != 0)
        {
            string detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            if (string.IsNullOrWhiteSpace(detail))
            {
                detail = $"Pandoc exited with code {exitCode}.";
            }

            return new PandocConvertResult(false, null, detail.Trim(), engineLabel);
        }

        if (!File.Exists(outputPath))
        {
            return new PandocConvertResult(false, null, "Pandoc finished but the output file was not created.", engineLabel);
        }

        return new PandocConvertResult(true, outputPath, null, engineLabel);
    }

    private static bool CommandExists(string command)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "where.exe",
                Arguments = command,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(3000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindEdgePath()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
        ];

        foreach (string path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>The printed page may show images and styles, but may not run or load anything else.</summary>
    private const string PrintPolicy =
        "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; " +
        "img-src file: data: https: http:; style-src 'unsafe-inline' file:; font-src file: data:\" />\n";

    private static readonly TimeSpan MaxRunTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Runs a program to its end. Both outputs are read together, because a full one would block the
    /// program, and the program stops when the person cancels or when it takes too long.
    /// </summary>
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(MaxRunTime);
        using Process process = StartProcess(fileName, arguments);
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It ended by itself in the meantime.
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"{Path.GetFileNameWithoutExtension(fileName)} did not finish within {MaxRunTime.TotalMinutes:0} minutes.");
        }
    }

    private static Process StartPandoc(IEnumerable<string> arguments) =>
        StartProcess("pandoc", arguments);

    private static Process StartProcess(string fileName, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        return Process.Start(startInfo)
               ?? throw new InvalidOperationException($"Failed to start {fileName}.");
    }
}
