using System.Buffers.Binary;

namespace Folio.App.Voice;

/// <summary>
/// Turns the packets of a microphone into a level and, while recording, into one channel of 16-bit sound.
/// Packets come on another thread than the page reads from.
/// </summary>
internal sealed class VoiceCapture(int rate, int channels, int bits, bool isFloat)
{
    private readonly object _gate = new();
    private readonly double[] _energy = new double[channels];
    private List<short>? _kept;
    private double _peak;

    public static bool CanRead(int bits, bool isFloat) => isFloat ? bits == 32 : bits is 16 or 24 or 32;

    public bool IsKeeping
    {
        get
        {
            lock (_gate)
            {
                return _kept is not null;
            }
        }
    }

    public TimeSpan Kept
    {
        get
        {
            lock (_gate)
            {
                return TimeSpan.FromSeconds((_kept?.Count ?? 0) / channels / (double)rate);
            }
        }
    }

    public void Keep()
    {
        lock (_gate)
        {
            Array.Clear(_energy);
            _kept = new List<short>(rate * channels * 4);
        }
    }

    public void Add(ReadOnlySpan<byte> packet, bool silent)
    {
        int size = bits / 8;
        int most = (int)(VoiceRecording.Longest.TotalSeconds * rate) * channels;
        lock (_gate)
        {
            int count = packet.Length / size / channels * channels;
            for (int i = 0; i < count; i++)
            {
                double sample = silent ? 0 : Read(packet.Slice(i * size, size));
                _peak = Math.Max(_peak, Math.Abs(sample));
                if (_kept is not null && _kept.Count < most)
                {
                    _energy[i % channels] += sample * sample;
                    _kept.Add((short)Math.Clamp(Math.Round(sample * 32_768), short.MinValue, short.MaxValue));
                }
            }
        }
    }

    /// <summary>The highest level since the last time this was asked.</summary>
    public double TakePeakDb()
    {
        lock (_gate)
        {
            double peak = _peak;
            _peak = 0;
            return 20 * Math.Log10(Math.Max(peak, 1e-6));
        }
    }

    /// <summary>
    /// The recording as a WAV file. Of several channels, the one with the most sound: averaging would halve a
    /// microphone on one input of a sound box, and hide that its sound was cut off.
    /// </summary>
    public byte[] Finish()
    {
        lock (_gate)
        {
            List<short> kept = _kept ?? throw new InvalidOperationException("Nothing is being recorded.");
            _kept = null;
            int channel = Array.IndexOf(_energy, _energy.Max());
            var samples = new short[kept.Count / channels];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = kept[i * channels + channel];
            }

            return WavFile.Write(samples, rate);
        }
    }

    public void Drop()
    {
        lock (_gate)
        {
            _kept = null;
        }
    }

    private double Read(ReadOnlySpan<byte> sample)
    {
        if (isFloat)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(sample);
            return float.IsFinite(value) ? value : 0;
        }

        return bits switch
        {
            16 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32_768.0,
            24 => (sample[0] | sample[1] << 8 | (sbyte)sample[2] << 16) / 8_388_608.0,
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2_147_483_648.0,
        };
    }
}
