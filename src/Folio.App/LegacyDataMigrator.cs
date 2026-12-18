using System.IO;

namespace Folio.App;

/// <summary>
/// One-way copy of MDReader AppData into Folio on first launch.
/// Never deletes the legacy folder.
/// </summary>
public static class LegacyDataMigrator
{
    public const string LegacyProductName = "MDReader";
    public const string ProductName = "Folio";

    public static void MigrateIfNeeded()
    {
        try
        {
            MigrateFolder(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LegacyProductName),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ProductName));

            MigrateFolder(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LegacyProductName),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductName),
                skipExisting: true);
        }
        catch
        {
            // Migration is best-effort; Folio still starts with empty settings if it fails.
        }
    }

    private static void MigrateFolder(string legacyRoot, string newRoot, bool skipExisting = false)
    {
        if (!Directory.Exists(legacyRoot))
        {
            return;
        }

        bool newHasSettings = File.Exists(Path.Combine(newRoot, "settings.json"));
        bool newHasLibrary = Directory.Exists(Path.Combine(newRoot, "Library")) &&
                             Directory.EnumerateFileSystemEntries(Path.Combine(newRoot, "Library")).Any();

        if (newHasSettings || newHasLibrary)
        {
            return;
        }

        if (Directory.Exists(newRoot) &&
            Directory.EnumerateFileSystemEntries(newRoot).Any() &&
            skipExisting)
        {
            return;
        }

        CopyDirectory(legacyRoot, newRoot);
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string dest = Path.Combine(destDir, Path.GetFileName(file));
            if (!File.Exists(dest))
            {
                File.Copy(file, dest);
            }
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }
}
