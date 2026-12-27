using System.IO;
using System.Text;

namespace Folio.App;

/// <summary>
/// Writes a file so that a crash or a full disk leaves either the old or the new version, never half of one.
/// </summary>
public static class AtomicFile
{
    public const string BackupSuffix = ".bak";

    public static void WriteAllText(string path, string contents, bool keepBackup = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(contents);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (keepBackup && File.Exists(path))
            {
                File.Copy(path, path + BackupSuffix, overwrite: true);
            }

            MoveWithRetry(temp, path);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>Virus scanners and sync clients hold a file for a moment after it is written.</summary>
    private static void MoveWithRetry(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 6)
            {
                Thread.Sleep(40 * attempt);
            }
        }
    }

    /// <summary>Moves a damaged file aside under a new name, so nothing is lost and nothing is overwritten.</summary>
    public static string? Quarantine(string path)
    {
        try
        {
            string kept = path + ".unreadable-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            File.Move(path, kept, overwrite: false);
            return kept;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
