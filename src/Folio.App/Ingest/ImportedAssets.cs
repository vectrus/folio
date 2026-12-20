using System.IO;
using System.Text.RegularExpressions;

namespace Folio.App.Ingest;

/// <summary>
/// Images that belong to an imported document (figures cropped from a scanned book). They live in
/// <c>Root\FolderName</c> while the text is unsaved, and the Markdown links to <c>FolderName/file.png</c>.
/// Saving copies them next to the .md file and rewrites the links.
/// </summary>
public sealed record ImportedAssets(string Root, string FolderName)
{
    private const int KeepDays = 14;

    public string FolderPath => Path.Combine(Root, FolderName);

    /// <summary>A name safe for a folder and for an unencoded Markdown link.</summary>
    public static string SafeFolderName(string fileNameWithoutExtension)
    {
        string safe = Regex.Replace(fileNameWithoutExtension ?? string.Empty, @"[^\p{L}\p{N}_-]+", "_").Trim('_');
        if (safe.Length > 60)
        {
            safe = safe[..60].Trim('_');
        }

        return (safe.Length == 0 ? "import" : safe) + "_images";
    }

    public static string NewImportRoot()
    {
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Folio",
            "imports",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>Points links at <paramref name="newFolder"/> instead of this folder.</summary>
    public string Rewrite(string markdown, string newFolder) =>
        (markdown ?? string.Empty).Replace($"]({FolderName}/", $"]({newFolder}/", StringComparison.Ordinal);

    /// <summary>
    /// Copies the images beside <paramref name="markdownPath"/> into "&lt;name&gt;_images" and returns the
    /// Markdown with links to that folder.
    /// </summary>
    public string CopyForSave(string markdown, string markdownPath)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(markdownPath)) ?? ".";
        string newFolder = SafeFolderName(Path.GetFileNameWithoutExtension(markdownPath));
        CopyTo(Path.Combine(dir, newFolder));
        return Rewrite(markdown, newFolder);
    }

    /// <summary>Fills this assets folder from another folder.</summary>
    public void CopyFrom(string sourceFolder)
    {
        Directory.CreateDirectory(FolderPath);
        foreach (string file in Directory.GetFiles(sourceFolder))
        {
            File.Copy(file, Path.Combine(FolderPath, Path.GetFileName(file)), overwrite: true);
        }
    }

    public void CopyTo(string destinationFolder)
    {
        if (!Directory.Exists(FolderPath))
        {
            return;
        }

        string source = Path.GetFullPath(FolderPath);
        string dest = Path.GetFullPath(destinationFolder);
        if (string.Equals(source, dest, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Directory.CreateDirectory(dest);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
        }
    }

    /// <summary>Removes old import folders (best effort) so unsaved imports do not pile up forever.</summary>
    public static void CleanOld()
    {
        try
        {
            string parent = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio", "imports");
            if (!Directory.Exists(parent))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(parent))
            {
                if (Directory.GetCreationTimeUtc(dir) < DateTime.UtcNow.AddDays(-KeepDays))
                {
                    try { Directory.Delete(dir, recursive: true); } catch { }
                }
            }
        }
        catch
        {
            // Housekeeping only.
        }
    }
}
