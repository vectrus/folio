using System.IO;

namespace Folio.App;

/// <summary>
/// Appends full exception detail (type, message, stack trace) to a plain-text
/// log so problems can be diagnosed after the fact without needing to
/// reproduce them interactively - the in-app error dialogs intentionally show
/// only a short, friendly message.
/// </summary>
public static class CrashLog
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Folio",
        "crash.log");

    private const long MaxLogBytes = 5 * 1024 * 1024;

    public static void Write(string context, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

            var file = new FileInfo(LogPath);
            if (file.Exists && file.Length > MaxLogBytes)
            {
                File.Move(LogPath, LogPath + ".old", overwrite: true);
            }

            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{Environment.NewLine}{ex}{Environment.NewLine}{new string('-', 80)}{Environment.NewLine}";
            File.AppendAllText(LogPath, entry);
        }
        catch
        {
            // Logging must never itself throw.
        }
    }
}
