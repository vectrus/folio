using System.IO;
using System.Text.Json;

namespace Folio.App.Voice;

/// <summary>
/// Which microphone Folio records from, and what it does with the sound. Kept at once and apart from the other
/// settings, like the recordings. It holds no sound.
/// </summary>
public sealed record MicrophoneSettings
{
    /// <summary>Null for the default microphone of Windows.</summary>
    public string? Id { get; init; }

    /// <summary>To name the microphone when it is not connected.</summary>
    public string? Name { get; init; }

    /// <summary>Records without the automatic gain and noise suppression of Windows.</summary>
    public bool WithoutWindowsProcessing { get; init; }

    // The next three change only the copy that goes to the speech server, never the recording.
    public bool CutSilence { get; init; } = true;
    public bool EvenLoudness { get; init; } = true;
    public bool CutRumble { get; init; }

    private static string FilePath => Path.Combine(AppSettings.SettingsDirectory, "microphone.json");

    /// <summary>The standard choices when nothing is kept yet or the file is damaged: they are easy to choose again.</summary>
    public static MicrophoneSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<MicrophoneSettings>(File.ReadAllText(FilePath)) ?? new MicrophoneSettings()
                : new MicrophoneSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("MicrophoneSettings", ex);
            return new MicrophoneSettings();
        }
    }

    public void Save() => AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this), keepBackup: false);
}
