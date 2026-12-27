using System.IO;

namespace Folio.App.Voice;

/// <summary>Reads a whole text, part by part, into one WAV file.</summary>
public static class ReadAloudService
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(350);

    public static async Task<string> ReadWithOwnVoiceAsync(
        string markdown,
        string language,
        SpeechServerClient server,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        VoiceClip example = VoiceRecording.ExampleOrOther(language)
            ?? throw new InvalidOperationException("Record your voice first, in Settings > My voice.");

        SpeechServerInfo info = await server.FindAsync(cancellationToken)
            ?? throw new InvalidOperationException("No speech server answers on this computer. See Help > Style and voice.");
        if (language == "nl" && !info.SpeaksDutch)
        {
            throw new InvalidOperationException(
                "The speech server runs a model that speaks English only. Set model.repo_id to chatterbox-multilingual " +
                "in its config.yaml and start it again.");
        }

        byte[] sound = ExampleSound.Of(example, MicrophoneSettings.Load());
        string name = ExampleSound.ServerFileName(sound);
        await server.SendRecordingAsync(sound, name, cancellationToken);
        return await ReadAsync(
            markdown,
            part => server.SpeakAsync(part, name, language, cancellationToken),
            progress,
            cancellationToken);
    }

    public static Task<string> ReadWithWindowsVoiceAsync(
        string markdown,
        WindowsVoice voice,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(
            markdown,
            part => Task.Run(() => WindowsVoices.Speak(voice, part), cancellationToken),
            progress,
            cancellationToken);

    internal static async Task<string> ReadAsync(
        string markdown,
        Func<string, Task<byte[]>> speak,
        IProgress<(int Done, int Total)>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> parts = SpeechText.Chunks(SpeechText.Paragraphs(markdown));
        if (parts.Count == 0)
        {
            throw new InvalidOperationException("There is no text to read aloud.");
        }

        var audio = new List<byte[]>(parts.Count);
        foreach (string part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report((audio.Count, parts.Count));
            audio.Add(await speak(part));
        }

        progress?.Report((parts.Count, parts.Count));
        string path = Path.Combine(Path.GetTempPath(), $"folio-read-{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(path, WavFile.Join(audio, Pause), cancellationToken);
        return path;
    }
}
