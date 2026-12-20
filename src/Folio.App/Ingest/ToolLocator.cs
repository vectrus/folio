using System.IO;

namespace Folio.App.Ingest;

/// <summary>Finds command-line tools installed with pip (OCRmyPDF, Marker) on Windows.</summary>
public static class ToolLocator
{
    /// <summary>
    /// Order: configured path, environment variable, PATH, per-user Python Scripts folders,
    /// and the Scripts folder next to any python.exe on PATH (system-wide installs such as C:\Python314).
    /// </summary>
    public static string? Find(string? configured, string envVar, string baseName)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured.Trim()))
        {
            return configured.Trim();
        }

        string? fromEnv = string.IsNullOrWhiteSpace(envVar) ? null : Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv.Trim()))
        {
            return fromEnv.Trim();
        }

        var dirs = new List<string>();
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

        foreach (string root in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python"),
                 })
        {
            try
            {
                if (Directory.Exists(root))
                {
                    foreach (string versionDir in Directory.GetDirectories(root))
                    {
                        dirs.Add(Path.Combine(versionDir, "Scripts"));
                    }
                }
            }
            catch
            {
                // Best effort lookup.
            }
        }

        foreach (string dir in dirs.ToList())
        {
            try
            {
                string trimmed = dir.Trim().Trim('"');
                if (trimmed.Length > 0 && File.Exists(Path.Combine(trimmed, "python.exe")))
                {
                    dirs.Add(Path.Combine(trimmed, "Scripts"));
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        foreach (string dir in dirs)
        {
            try
            {
                foreach (string ext in new[] { ".exe", ".cmd", ".bat" })
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), baseName + ext);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }
}
