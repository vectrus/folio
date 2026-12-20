using System.Collections.Concurrent;
using System.IO;

namespace Folio.App.Library;

internal static class LibraryRootLocks
{
    private static readonly ConcurrentDictionary<string, object> Locks = new(StringComparer.OrdinalIgnoreCase);

    public static object GetLock(string libraryRoot) => Locks.GetOrAdd(NormalizeKey(libraryRoot), static _ => new object());

    private static string NormalizeKey(string libraryRoot)
    {
        try
        {
            return Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return libraryRoot;
        }
    }
}
