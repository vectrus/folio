using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Folio.App.Ai;

namespace Folio.App.Library;

/// <summary>
/// The open points of an article and how each one ended, beside the record of its sources. A file of its own:
/// a record of sources that holds none would say that the article had none.
/// </summary>
public sealed class OpenPointStore(LibraryStore store)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private string? PathFor(string itemId) => Regex.IsMatch(itemId, "^[0-9a-f]{16,32}$")
        ? Path.Combine(store.Root, ResearchOriginStore.FolderName, itemId + ".points.json")
        : null;

    public IReadOnlyList<OpenPoint> Load(string itemId)
    {
        try
        {
            return PathFor(itemId) is { } path && File.Exists(path)
                ? JsonSerializer.Deserialize<List<OpenPoint>>(File.ReadAllText(path), JsonOptions) ?? []
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("OpenPointStore.Load", ex);
            return [];
        }
    }

    public void Keep(string itemId, IReadOnlyList<OpenPoint> points)
    {
        if (PathFor(itemId) is { } path && (points.Count > 0 || File.Exists(path)))
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(points, JsonOptions));
        }
    }
}
