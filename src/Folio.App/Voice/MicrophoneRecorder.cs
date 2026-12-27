using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Folio.App.Voice;

/// <summary>What the recording page needs. Tests put a pretend microphone in its place.</summary>
public interface IVoiceRecorder : IDisposable
{
    bool IsRecording { get; }
    void Start();
    string Stop();
    void Cancel();
}

/// <summary>
/// Records from the default microphone with the multimedia commands that every Windows version has.
/// All calls must come from one thread; the window uses its own.
/// </summary>
public sealed class MicrophoneRecorder : IVoiceRecorder
{
    private const string Alias = "folio_voice";
    private bool _open;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
    private static extern int MciSendString(string command, StringBuilder? answer, int answerLength, IntPtr callback);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciGetErrorStringW")]
    private static extern bool MciGetErrorString(int error, StringBuilder text, int length);

    public bool IsRecording => _open;

    public void Start()
    {
        Cancel();
        Send($"open new type waveaudio alias {Alias}");
        _open = true;
        try
        {
            // The parts depend on each other, so they go in one command.
            Send($"set {Alias} time format ms bitspersample 16 channels 1 samplespersec 44100 bytespersec 88200 alignment 2");
            Send($"record {Alias}");
        }
        catch
        {
            Cancel();
            throw;
        }
    }

    public string Stop()
    {
        if (!_open)
        {
            throw new InvalidOperationException("Nothing is being recorded.");
        }

        string path = Path.Combine(Path.GetTempPath(), $"folio-{Guid.NewGuid():N}.wav");
        try
        {
            Send($"stop {Alias}");
            Send($"save {Alias} \"{path}\"");
        }
        finally
        {
            Cancel();
        }

        return path;
    }

    public void Cancel()
    {
        if (_open)
        {
            _open = false;
            _ = MciSendString($"close {Alias}", null, 0, IntPtr.Zero);
        }
    }

    public void Dispose() => Cancel();

    private static void Send(string command)
    {
        int error = MciSendString(command, null, 0, IntPtr.Zero);
        if (error == 0)
        {
            return;
        }

        var text = new StringBuilder(256);
        MciGetErrorString(error, text, text.Capacity);
        throw new InvalidOperationException(
            $"Windows could not record: {text}. Check that a microphone is connected and that desktop apps may use it " +
            "(Settings > Privacy & security > Microphone).");
    }
}
