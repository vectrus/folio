using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Folio.App.Library;

namespace Folio.App;

/// <summary>One text that was not saved when Folio stopped.</summary>
public sealed record RecoveryEntry(string Id, string Title, string? Path, string Markdown, DateTimeOffset Utc, int ProcessId, LibraryItemRef? LibraryItem = null)
{
    public string TabTitle => Title + " (recovered)";
}

/// <summary>
/// Keeps a copy of unsaved tabs and AI sessions while they are open. A normal close removes the copy;
/// after a crash or power cut, Folio offers it again. Nothing here leaves the computer.
/// </summary>
public static class RecoveryStore
{
    private static readonly TimeSpan KeepAfterDismiss = TimeSpan.FromDays(30);

    public static string Folder => Path.Combine(AppSettings.SettingsDirectory, "recovery");

    private static string PathFor(string id) => Path.Combine(Folder, id + ".json");

    public static void Keep(string id, string title, string? path, string markdown, LibraryItemRef? libraryItem = null)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return;
        }

        try
        {
            var entry = new RecoveryEntry(id, title, path, markdown, DateTimeOffset.UtcNow, Environment.ProcessId, libraryItem);
            AtomicFile.WriteAllText(PathFor(id), JsonSerializer.Serialize(entry));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("RecoveryStore.Keep", ex);
        }
    }

    public static void Forget(string id)
    {
        try
        {
            File.Delete(PathFor(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder does not exist yet, or a scanner holds the file. It is offered once more at most.
        }
    }

    /// <summary>What an earlier run left behind. Texts of a Folio window that is still open are not included.</summary>
    public static IReadOnlyList<RecoveryEntry> List()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        var entries = new List<RecoveryEntry>();
        foreach (string file in Directory.GetFiles(Folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(file)) is { } entry && !IsRunning(entry.ProcessId))
                {
                    entries.Add(entry);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                CrashLog.Write("RecoveryStore.List " + file, ex);
            }
        }

        return entries.OrderBy(e => e.Utc).ToList();
    }

    /// <summary>The person said no. The text stays in the folder for a month in case that was a mistake.</summary>
    public static void Dismiss(IEnumerable<RecoveryEntry> entries)
    {
        foreach (RecoveryEntry entry in entries)
        {
            try
            {
                File.Move(PathFor(entry.Id), PathFor(entry.Id) + ".dismissed", overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashLog.Write("RecoveryStore.Dismiss", ex);
            }
        }
    }

    public static void RemoveOldDismissed()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(Folder, "*.dismissed"))
        {
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > KeepAfterDismiss)
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashLog.Write("RecoveryStore.RemoveOldDismissed", ex);
            }
        }
    }

    private static bool IsRunning(int processId)
    {
        if (processId == Environment.ProcessId)
        {
            return true;
        }

        try
        {
            using Process process = Process.GetProcessById(processId);
            using Process current = Process.GetCurrentProcess();
            return process.ProcessName == current.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
