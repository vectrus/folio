using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Folio.App.Voice;

/// <summary>
/// The one recording of the person's own voice. It stays in the Folio settings folder on this computer
/// and counts only together with the consent that was given for it.
/// </summary>
public static class VoiceRecording
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(8);

    /// <summary>The speech server refuses an example longer than 30 seconds.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(28);

    private sealed record Consent(DateTimeOffset GivenUtc, string Statement, string RecordingHash);

    public const string ConsentStatement =
        "This is my own voice. Folio may use it on this computer to read my texts aloud.";

    public static string Folder => Path.Combine(AppSettings.SettingsDirectory, "voice");
    public static string FilePath => Path.Combine(Folder, "my-voice.wav");
    private static string ConsentPath => Path.Combine(Folder, "consent.json");

    public static bool Exists => File.Exists(FilePath);

    /// <summary>True when there is a recording and the consent belongs to exactly that recording.</summary>
    public static bool IsReady
    {
        get
        {
            try
            {
                return Exists &&
                       File.Exists(ConsentPath) &&
                       JsonSerializer.Deserialize<Consent>(File.ReadAllText(ConsentPath)) is { } consent &&
                       consent.RecordingHash == HashOf(FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>Changes with the recording, so the speech server never keeps using an old one.</summary>
    public static string ServerFileName => $"folio-my-voice-{HashOf(FilePath)[..12].ToLowerInvariant()}.wav";

    public static void Keep(string recordedPath, bool consentGiven)
    {
        if (!consentGiven)
        {
            throw new InvalidOperationException("Confirm first that this is your own voice.");
        }

        TimeSpan length = WavFile.Length(recordedPath);
        if (length < Shortest)
        {
            throw new InvalidOperationException(
                $"This recording is {length.TotalSeconds:0} seconds long. Read for at least {Shortest.TotalSeconds:0} seconds.");
        }

        Directory.CreateDirectory(Folder);
        File.Copy(recordedPath, FilePath, overwrite: true);
        AtomicFile.WriteAllText(
            ConsentPath,
            JsonSerializer.Serialize(new Consent(DateTimeOffset.UtcNow, ConsentStatement, HashOf(FilePath))));
    }

    public static void Delete()
    {
        File.Delete(ConsentPath);
        File.Delete(FilePath);
    }

    private static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
