using System.IO;
using System.Text;
using Folio.App.Ingest;

namespace Folio.App;

/// <summary>
/// Combines ordered Markdown / DOCX / PDF paths (or open-tab Markdown) into
/// one Markdown document. Failed disk files are skipped when others succeed.
/// </summary>
public static class MarkdownCombiner
{
    public static Task<CombineResult> CombineAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var sources = (paths ?? Array.Empty<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(CombineSource.FromPath)
            .ToList();

        return CombineAsync(sources, cancellationToken);
    }

    public static async Task<CombineResult> CombineAsync(
        IReadOnlyList<CombineSource> sources,
        CancellationToken cancellationToken = default)
    {
        if (sources is null || sources.Count == 0)
        {
            return CombineResult.Fail("At least one document is required.");
        }

        var included = new List<string>();
        var skipped = new List<CombineSkippedFile>();
        var sections = new List<(string Title, string Content)>();

        foreach (CombineSource source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!source.IsFromPath)
            {
                if (string.IsNullOrWhiteSpace(source.Markdown))
                {
                    skipped.Add(new CombineSkippedFile(
                        source.DisplayKey,
                        source.Title,
                        "This open tab has no text to combine."));
                    continue;
                }

                string tabContent = MarkdownListPreprocessor.Preprocess(source.Markdown);
                sections.Add((source.Title, tabContent.TrimEnd()));
                included.Add(source.Title);
                continue;
            }

            string path = source.Path!;
            string fileName = Path.GetFileName(path);
            string title = string.IsNullOrWhiteSpace(source.Title)
                ? Path.GetFileNameWithoutExtension(path)
                : source.Title;

            DocumentIngestResult ingest = await DocumentIngestService.IngestAsync(path, cancellationToken);
            if (!ingest.Success || string.IsNullOrWhiteSpace(ingest.Markdown))
            {
                skipped.Add(new CombineSkippedFile(
                    path,
                    fileName,
                    ingest.ErrorMessage ?? "Could not extract text from this file."));
                continue;
            }

            string content = MarkdownListPreprocessor.Preprocess(ingest.Markdown);
            sections.Add((title, content.TrimEnd()));
            included.Add(fileName);
        }

        if (sections.Count == 0)
        {
            string detail = skipped.Count == 0
                ? "No documents could be combined."
                : "No documents could be combined. Every file was skipped:\n\n" +
                  string.Join("\n\n", skipped.Select(s => $"• {s.FileName}: {s.Reason}"));

            return CombineResult.Fail(detail, skipped);
        }

        var sb = new StringBuilder();
        for (int i = 0; i < sections.Count; i++)
        {
            if (i > 0)
            {
                sb.Append("\n\n---\n\n");
            }

            sb.Append("# ").Append(sections[i].Title).Append("\n\n");
            sb.Append(sections[i].Content);
            sb.Append('\n');
        }

        return CombineResult.Ok(sb.ToString(), included, skipped);
    }
}
