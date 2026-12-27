using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Folio.App.Ingest;
using Folio.App.Library;
using Folio.App.Search;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>
/// Picks files or URLs and turns them into session sources. Optionally stores a copy in memory.
/// </summary>
public static class SessionSourceIngest
{
    public const string FileFilter =
        "Documents|*.md;*.markdown;*.docx;*.pdf|" +
        "Markdown|*.md;*.markdown|Word|*.docx|PDF|*.pdf|All files|*.*";

    public static async Task<IReadOnlyList<SessionSource>> PickFilesAsync(
        Window owner,
        bool saveToMemory,
        bool restoreHidden = false)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add files or books to this session",
            Filter = FileFilter,
            Multiselect = true,
        };

        if (dialog.ShowDialog(owner) != true)
        {
            return Array.Empty<SessionSource>();
        }

        var added = new List<SessionSource>();
        var errors = new List<string>();
        foreach (string path in dialog.FileNames)
        {
            try
            {
                var result = await ImportProgressWindow.RunAsync(
                    owner,
                    $"Reading {Path.GetFileName(path)}",
                    (progress, ct) => DocumentIngestService.IngestAsync(path, progress, ct));
                if (!result.Success || string.IsNullOrWhiteSpace(result.Markdown))
                {
                    errors.Add($"{Path.GetFileName(path)}: {result.ErrorMessage ?? "ingest failed"}");
                    continue;
                }

                string title = Path.GetFileNameWithoutExtension(path);
                if (saveToMemory)
                {
                    TrySaveToMemory(title, result.Markdown!, path, restoreHidden);
                }

                added.Add(new SessionSource(title, SessionSourceKind.File, result.Markdown!, hint: path));
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{Path.GetFileName(path)}: cancelled");
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        if (errors.Count > 0)
        {
            MessageBox.Show(
                owner,
                $"Added {added.Count} file(s).\n\n" + string.Join("\n", errors.Take(8)),
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        return added;
    }

    public static Task<SessionSource?> PickUrlAsync(Window owner, bool saveToMemory, bool restoreHidden = false)
    {
        var dialog = new ImportUrlDialog { Owner = owner };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ResultMarkdown))
        {
            return Task.FromResult<SessionSource?>(null);
        }

        string title = string.IsNullOrWhiteSpace(dialog.ResultDisplayName)
            ? "Imported URL"
            : dialog.ResultDisplayName!;
        string? url = TryExtractUrl(dialog.ResultMarkdown!);
        if (saveToMemory)
        {
            TrySaveToMemory(title, dialog.ResultMarkdown!, url, restoreHidden);
        }

        return Task.FromResult<SessionSource?>(
            new SessionSource(title, SessionSourceKind.Url, dialog.ResultMarkdown!, url: url, hint: url));
    }

    /// <summary>A book comes with the passages that Folio read. Any other result is read from its page.</summary>
    public static async Task<SessionSource?> FromHitAsync(Window owner, WebSearchHit hit, bool saveToMemory)
    {
        if (hit.BookText.Length == 0)
        {
            return await IngestUrlAsync(owner, hit.Url, hit.Title, saveToMemory);
        }

        if (saveToMemory)
        {
            TrySaveToMemory(hit.Title, hit.BookText, hit.Url);
        }

        return new SessionSource(hit.Title, SessionSourceKind.Url, hit.BookText, url: hit.Url, hint: hit.Snippet);
    }

    public static async Task<SessionSource?> IngestUrlAsync(
        Window owner,
        string url,
        string? title,
        bool saveToMemory)
    {
        try
        {
            var result = await ImportProgressWindow.RunAsync(
                owner,
                "Reading " + url,
                (_, ct) => UrlIngestService.IngestAsync(url, cancellationToken: ct));
            if (!result.Success || string.IsNullOrWhiteSpace(result.Markdown))
            {
                MessageBox.Show(
                    owner,
                    result.ErrorMessage ?? "This URL cannot be imported.",
                    "Folio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            string resolvedTitle = string.IsNullOrWhiteSpace(title)
                ? (string.IsNullOrWhiteSpace(result.SourceFileName) ? url : result.SourceFileName!)
                : title.Trim();
            if (saveToMemory)
            {
                TrySaveToMemory(resolvedTitle, result.Markdown!, url);
            }

            return new SessionSource(resolvedTitle, SessionSourceKind.Url, result.Markdown!, url: url, hint: url);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
    }

    public static SessionSource? PickText(Window owner, bool saveToMemory)
    {
        var dialog = new AddTextSourceDialog { Owner = owner };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        return FromPastedText(dialog.ResultTitle, dialog.ResultMarkdown, saveToMemory);
    }

    public static SessionSource? FromPastedText(string? title, string? markdown, bool saveToMemory)
    {
        string body = markdown?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string resolvedTitle = string.IsNullOrWhiteSpace(title) ? GuessPastedTitle(body) : title.Trim();
        string hint = "pasted:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        if (saveToMemory)
        {
            TrySaveToMemory(resolvedTitle, body, hint);
        }

        return new SessionSource(resolvedTitle, SessionSourceKind.Text, body, hint: hint);
    }

    public static string GuessPastedTitle(string markdown)
    {
        foreach (string raw in (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim().TrimStart('#').Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            return line.Length <= 80 ? line : line[..77].TrimEnd() + "...";
        }

        return "Pasted notes";
    }

    public static SessionSource FromMemoryHit(LibraryStore store, GeometricMemoryHit hit, bool fullerText)
    {
        string markdown;
        try
        {
            markdown = store.ReadItemMarkdown(hit.Node.ProjectId, hit.Node.ItemId);
        }
        catch
        {
            markdown = hit.Excerpt;
        }

        if (!fullerText)
        {
            markdown = GeometricMemoryMath.MakeExcerpt(markdown, 8_000);
        }

        return new SessionSource(
            hit.Node.Title,
            SessionSourceKind.Memory,
            markdown,
            url: hit.Publication?.Url,
            hint: hit.Node.Id,
            libraryProjectId: hit.Node.ProjectId,
            libraryItemId: hit.Node.ItemId,
            publication: hit.Publication);
    }

    public static bool TrySaveToMemory(
        string title,
        string markdown,
        string? sourceHint,
        bool restoreHidden = false)
    {
        try
        {
            var memory = MemoryLibraryStore.FromSettings();
            memory.Save(
                title,
                markdown,
                LibraryItemKind.Source,
                sourceHint,
                restoreHidden);
            return memory.LastSaveRestoredHidden;
        }
        catch
        {
            // Session attach still succeeds if memory save fails.
            return false;
        }
    }

    private static string? TryExtractUrl(string markdown)
    {
        foreach (string url in Ai.ResearchProvenance.ExtractUrls(markdown))
        {
            return url;
        }

        return null;
    }
}
