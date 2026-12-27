using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Folio.App.Library;

namespace Folio.App.Voice;

/// <summary>One recorded passage, with exactly the words that were read.</summary>
public sealed record VoiceClip(
    string Id,
    string Language,
    string Text,
    string Title,
    double Seconds,
    DateTimeOffset RecordedUtc,
    string Hash,
    IReadOnlyList<string> Remarks)
{
    public bool CanBeExample => Seconds >= VoiceRecording.ShortestExample.TotalSeconds;
}

/// <summary>A document the person reads from. Only where it is; the text stays in its own place.</summary>
public sealed record VoiceText(string Language, string Title, LibraryItemRef? Item = null, string? FilePath = null)
{
    public bool IsSame(VoiceText other) =>
        Language == other.Language &&
        Item?.ItemId == other.Item?.ItemId &&
        string.Equals(FilePath, other.FilePath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Recordings of the person's own voice. They stay in the Folio settings folder on this computer and count only
/// together with the consent that was given for them. One recording per language is the example for the speech server.
/// </summary>
public static class VoiceRecording
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(2);

    /// <summary>Clips of 2 to 20 seconds also suit training a speech model later.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    /// <summary>Chatterbox listens to the first 6 to 10 seconds of the example.</summary>
    public static readonly TimeSpan ShortestExample = TimeSpan.FromSeconds(6);

    public const string ConsentStatement =
        "This is my own voice. Folio may use it on this computer to read my texts aloud.";

    private sealed class Index
    {
        public DateTimeOffset? ConsentGivenUtc { get; set; }
        public string? ConsentStatement { get; set; }
        public Dictionary<string, string> Examples { get; set; } = [];
        public List<VoiceClip> Clips { get; set; } = [];
        public List<VoiceText> Texts { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Folder => Path.Combine(AppSettings.SettingsDirectory, "voice");
    private static string ClipFolder => Path.Combine(Folder, "clips");
    private static string IndexPath => Path.Combine(Folder, "recordings.json");

    public static string FileOf(VoiceClip clip) => Path.Combine(ClipFolder, clip.Id + ".wav");

    public static bool HasConsent => Load().ConsentGivenUtc is not null;

    public static IReadOnlyList<VoiceClip> Clips(string language) =>
        Load().Clips.Where(c => c.Language == language).ToList();

    public static bool HasClips => Load().Clips.Count > 0;

    public static VoiceClip? FindClip(string language, string text) =>
        Load().Clips.LastOrDefault(c => c.Language == language && c.Text == text);

    public static void GiveConsent()
    {
        Index index = Load();
        index.ConsentGivenUtc ??= DateTimeOffset.UtcNow;
        index.ConsentStatement = ConsentStatement;
        Save(index);
    }

    /// <summary>
    /// Keeps a recording of <paramref name="text"/>, in place of an earlier one of the same text. The first good
    /// recording that is long enough becomes the example for its language.
    /// </summary>
    public static VoiceClip Keep(string recordedPath, string language, string text, string title)
    {
        Index index = Load();
        if (index.ConsentGivenUtc is null)
        {
            throw new InvalidOperationException("Confirm first that this is your own voice.");
        }

        byte[] audio = File.ReadAllBytes(recordedPath);
        SoundCheck check = SoundCheck.Of(audio, text);
        if (check.Length < Shortest)
        {
            throw new InvalidOperationException("This recording is too short. Press Record, read the text, and then press Stop.");
        }

        if (check.IsSilent)
        {
            throw new InvalidOperationException("Folio hears nothing in this recording. Check which microphone Windows uses.");
        }

        var clip = new VoiceClip(
            Guid.NewGuid().ToString("N"),
            language,
            text,
            title,
            Math.Round(check.Length.TotalSeconds, 1),
            DateTimeOffset.UtcNow,
            HashOf(audio),
            check.Remarks);
        Directory.CreateDirectory(ClipFolder);
        File.WriteAllBytes(FileOf(clip), audio);

        List<VoiceClip> replaced = index.Clips.Where(c => c.Language == language && c.Text == text).ToList();
        index.Clips.RemoveAll(replaced.Contains);
        index.Clips.Add(clip);
        string? example = index.Examples.GetValueOrDefault(language);
        if (example is null || replaced.Any(c => c.Id == example))
        {
            index.Examples.Remove(language);
            VoiceClip? next = clip.CanBeExample && clip.Remarks.Count == 0 ? clip : BestExample(index, language);
            if (next is not null)
            {
                index.Examples[language] = next.Id;
            }
        }

        Save(index);
        foreach (VoiceClip old in replaced)
        {
            File.Delete(FileOf(old));
        }

        return clip;
    }

    private static VoiceClip? BestExample(Index index, string language) =>
        index.Clips.LastOrDefault(c => c.Language == language && c.CanBeExample && c.Remarks.Count == 0);

    public static void UseAsExample(VoiceClip clip)
    {
        if (!clip.CanBeExample)
        {
            throw new InvalidOperationException(
                $"An example needs at least {ShortestExample.TotalSeconds:0} seconds. Choose a longer recording.");
        }

        Index index = Load();
        index.Examples[clip.Language] = clip.Id;
        Save(index);
    }

    /// <summary>The chosen example for exactly this language, when its file is still the one that was recorded.</summary>
    public static VoiceClip? ExampleFor(string language)
    {
        Index index = Load();
        return index.ConsentGivenUtc is not null &&
               index.Examples.TryGetValue(language, out string? id) &&
               index.Clips.FirstOrDefault(c => c.Id == id) is { } clip &&
               IsUnchanged(clip)
            ? clip
            : null;
    }

    /// <summary>The example for this language, or else the one for the other language.</summary>
    public static VoiceClip? ExampleOrOther(string language) =>
        ExampleFor(language) ?? ExampleFor(language == "nl" ? "en" : "nl");

    /// <summary>True when there is an example that Read aloud can use.</summary>
    public static bool IsReady
    {
        get
        {
            try
            {
                return ExampleOrOther("nl") is not null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>Changes with the recording, so the speech server never keeps using an old one.</summary>
    public static string ServerFileName(VoiceClip clip) => $"folio-my-voice-{clip.Hash[..12].ToLowerInvariant()}.wav";

    public static void Delete(VoiceClip clip)
    {
        Index index = Load();
        File.Delete(FileOf(clip));
        index.Clips.RemoveAll(c => c.Id == clip.Id);
        if (index.Examples.GetValueOrDefault(clip.Language) == clip.Id)
        {
            index.Examples.Remove(clip.Language);
            if (BestExample(index, clip.Language) is { } next)
            {
                index.Examples[clip.Language] = next.Id;
            }
        }

        Save(index);
    }

    /// <summary>Removes every recording and the consent, also when the list itself cannot be read.</summary>
    public static void DeleteAll()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        if (Directory.Exists(ClipFolder))
        {
            foreach (string file in Directory.GetFiles(ClipFolder, "*.wav"))
            {
                File.Delete(file);
            }
        }

        // The single recording that earlier versions kept.
        foreach (string file in new[] { "my-voice.wav", "consent.json", "recordings.json", "recordings.json" + AtomicFile.BackupSuffix })
        {
            File.Delete(Path.Combine(Folder, file));
        }
    }

    public static IReadOnlyList<VoiceText> Texts(string language) =>
        Load().Texts.Where(t => t.Language == language).ToList();

    public static void RememberText(VoiceText text)
    {
        Index index = Load();
        index.Texts.RemoveAll(text.IsSame);
        index.Texts.Add(text);
        Save(index);
    }

    private static bool IsUnchanged(VoiceClip clip)
    {
        string path = FileOf(clip);
        return File.Exists(path) && HashOf(File.ReadAllBytes(path)) == clip.Hash;
    }

    private static Index Load()
    {
        if (!Directory.Exists(Folder) || !File.Exists(IndexPath))
        {
            return new Index();
        }

        try
        {
            return JsonSerializer.Deserialize<Index>(File.ReadAllText(IndexPath)) ?? new Index();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Folio cannot read the list of your recordings ({IndexPath}). The recordings themselves are untouched. " +
                $"The file with {AtomicFile.BackupSuffix} behind its name holds the list before the last change.", ex);
        }
    }

    private static void Save(Index index) =>
        AtomicFile.WriteAllText(IndexPath, JsonSerializer.Serialize(index, Json), keepBackup: true);

    private static string HashOf(byte[] audio) => Convert.ToHexString(SHA256.HashData(audio));
}
