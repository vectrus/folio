using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Folio.App.Voice;

/// <summary>A connected microphone.</summary>
public sealed record Microphone(string Id, string Name, int Rate, bool IsDefault)
{
    /// <summary>The speech model works at 24,000 samples per second. Bluetooth headsets often deliver less.</summary>
    public bool IsTelephoneQuality => Rate is > 0 and < 24_000;
}

/// <summary>The level of a microphone in Windows, from 0 to 1. It counts for every program.</summary>
public readonly record struct MicrophoneLevel(double Value, bool IsMuted);

/// <summary>
/// What the recording page needs. Tests put a pretend microphone in its place. All calls come from the window's
/// own thread. Nothing here opens the microphone except <see cref="Listen"/> and <see cref="Start"/>.
/// </summary>
public interface IVoiceRecorder : IDisposable
{
    IReadOnlyList<Microphone> Microphones();
    MicrophoneLevel LevelOf(string microphoneId);
    void SetLevel(string microphoneId, double value);

    /// <summary>The microphone is open, for the level only or for a recording.</summary>
    bool IsListening { get; }
    bool IsRecording { get; }

    /// <summary>Opens the microphone for the level. No sound is kept.</summary>
    void Listen(MicrophoneSettings settings);

    /// <summary>Starts a recording, on the open microphone or by opening it.</summary>
    void Start(MicrophoneSettings settings);

    /// <summary>The length so far. Stays zero until the microphone delivers sound.</summary>
    TimeSpan Recorded { get; }

    /// <summary>The highest level since the last call, in decibels below the maximum.</summary>
    double TakePeakDb();

    /// <summary>Why the sound stopped by itself, or null.</summary>
    string? Problem { get; }

    /// <summary>Ends the recording and gives it as a WAV file in memory. A microphone opened by Listen stays open.</summary>
    byte[] Stop();

    /// <summary>Closes the microphone and drops an unfinished recording.</summary>
    void Cancel();
}

/// <summary>Records with Windows Core Audio, in the format that the microphone delivers.</summary>
public sealed class MicrophoneRecorder : IVoiceRecorder
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    private readonly bool _fromSpeakers;
    private MMDevice? _device;
    private WasapiRecorder? _recorder;
    private VoiceCapture? _capture;
    private bool _stayOpen;
    private long _lastSound;
    private volatile string? _problem;

    public MicrophoneRecorder()
    {
    }

    /// <summary>For trials without a microphone: records what the computer itself plays.</summary>
    internal MicrophoneRecorder(bool fromSpeakers) => _fromSpeakers = fromSpeakers;

    public bool IsListening => _recorder is not null;

    public bool IsRecording => _capture?.IsKeeping == true;

    public TimeSpan Recorded => _capture?.Kept ?? TimeSpan.Zero;

    public double TakePeakDb() => _capture?.TakePeakDb() ?? -120;

    public string? Problem => _problem ??
        (_recorder is not null && Environment.TickCount64 - Interlocked.Read(ref _lastSound) > LongestWait.TotalMilliseconds
            ? "The microphone gives no sound. Connect it again, or choose another one."
            : null);

    public IReadOnlyList<Microphone> Microphones() => Explained(() =>
    {
        using var devices = new MMDeviceEnumerator();

        // Windows has a separate default for calls. This is the one for everything else.
        string? standard = null;
        if (devices.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out MMDevice? found) && found is not null)
        {
            using (found)
            {
                standard = found.ID;
            }
        }

        var list = new List<Microphone>();
        using MMDeviceCollection active = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        foreach (MMDevice device in active)
        {
            using (device)
            {
                list.Add(new Microphone(device.ID, device.FriendlyName, RateOf(device), device.ID == standard));
            }
        }

        return list;
    });

    public MicrophoneLevel LevelOf(string microphoneId) => Explained(() =>
    {
        using var devices = new MMDeviceEnumerator();
        using MMDevice device = devices.GetDevice(microphoneId);
        AudioEndpointVolume volume = device.AudioEndpointVolume;
        return new MicrophoneLevel(volume.MasterVolumeLevelScalar, volume.Mute);
    });

    public void SetLevel(string microphoneId, double value) => Explained(() =>
    {
        using var devices = new MMDeviceEnumerator();
        using MMDevice device = devices.GetDevice(microphoneId);
        device.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(value, 0, 1);
        return true;
    });

    public void Listen(MicrophoneSettings settings)
    {
        Open(settings);
        _stayOpen = true;
    }

    public void Start(MicrophoneSettings settings)
    {
        if (!IsListening || Problem is not null)
        {
            Open(settings);
        }

        _capture!.Keep();
    }

    public byte[] Stop()
    {
        byte[] sound = (_capture ?? throw new InvalidOperationException("Nothing is being recorded.")).Finish();
        if (!_stayOpen)
        {
            Cancel();
        }

        return sound;
    }

    public void Cancel()
    {
        _capture?.Drop();
        _capture = null;
        _stayOpen = false;
        _problem = null;
        WasapiRecorder? recorder = _recorder;
        MMDevice? device = _device;
        _recorder = null;
        _device = null;
        try
        {
            recorder?.Dispose();
            device?.Dispose();
        }
        catch (Exception ex)
        {
            // A microphone that was pulled out can refuse to close. There is nothing left to do then.
            CrashLog.Write("MicrophoneRecorder", ex);
        }
    }

    public void Dispose() => Cancel();

    private void Open(MicrophoneSettings settings)
    {
        Cancel();
        try
        {
            Explained(() =>
            {
                using var devices = new MMDeviceEnumerator();
                DataFlow flow = _fromSpeakers ? DataFlow.Render : DataFlow.Capture;
                _device = settings.Id is null
                    ? devices.GetDefaultAudioEndpoint(flow, Role.Console)
                    : devices.GetDevice(settings.Id);
                if (_device.State != DeviceState.Active)
                {
                    throw new InvalidOperationException("This microphone is not connected. Connect it, or choose another one.");
                }

                WasapiRecorderBuilder builder = new WasapiRecorderBuilder().WithDevice(_device).WithSharedMode();
                if (_fromSpeakers)
                {
                    builder = builder.WithLoopbackCapture();
                }
                else if (settings.WithoutWindowsProcessing)
                {
                    builder = builder.WithRawMode();
                }

                _recorder = builder.Build();
                WaveFormat format = _recorder.WaveFormat;
                if (format is WaveFormatExtensible extensible)
                {
                    format = extensible.ToStandardWaveFormat();
                }

                bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
                if ((!isFloat && format.Encoding != WaveFormatEncoding.Pcm) || !VoiceCapture.CanRead(format.BitsPerSample, isFloat))
                {
                    throw new InvalidOperationException("Folio cannot read the sound format of this microphone. Choose another one.");
                }

                var capture = new VoiceCapture(format.SampleRate, format.Channels, format.BitsPerSample, isFloat);
                Interlocked.Exchange(ref _lastSound, Environment.TickCount64);
                _recorder.DataAvailable += (packet, flags, _, _) =>
                {
                    if (packet.Length > 0)
                    {
                        Interlocked.Exchange(ref _lastSound, Environment.TickCount64);
                        capture.Add(packet, flags.HasFlag(AudioClientBufferFlags.Silent));
                    }
                };
                _recorder.RecordingStopped += (_, e) =>
                {
                    // Also after our own stop, and possibly later than the next start.
                    if (ReferenceEquals(capture, _capture))
                    {
                        _problem = e.Exception is null ? "The microphone stopped." : Explain(e.Exception);
                    }
                };
                _capture = capture;
                _recorder.StartRecording();
                return true;
            });
        }
        catch
        {
            Cancel();
            throw;
        }
    }

    private static int RateOf(MMDevice device)
    {
        try
        {
            using AudioClient client = device.CreateAudioClient();
            return client.MixFormat.SampleRate;
        }
        catch (Exception)
        {
            // Without permission the name is still useful in the list. Recording gives the real reason.
            return 0;
        }
    }

    private static T Explained<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is not InvalidOperationException || ex.HResult is not unchecked((int)0x80131509))
        {
            throw new InvalidOperationException(Explain(ex), ex);
        }
    }

    internal static string Explain(Exception error) => unchecked((uint)error.HResult) switch
    {
        0x80070005 => "Windows does not let Folio use the microphone. Allow it for desktop apps in Windows " +
                      "Settings > Privacy & security > Microphone.",
        0x88890004 or 0x88890026 => "The microphone was disconnected, or its settings in Windows changed.",
        0x8889000A => "Another program uses this microphone alone. Close that program, or choose another microphone.",
        0x88890008 or 0x88890021 => "This microphone cannot do that. Turn off \"Record without Windows' sound processing\" under More sound settings.",
        0x80070490 => "Windows does not find this microphone. Connect it, or choose another one.",
        0x88890010 => "The sound service of Windows does not run. Restart the computer.",
        _ => $"Windows could not use the microphone: {error.Message.TrimEnd('.')}. Connect it again, or choose another one.",
    };
}
