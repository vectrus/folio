using System.IO;
using System.Security.Cryptography;

namespace Folio.App.Voice;

/// <summary>
/// The copy of the example that goes to the speech server. It is made in memory when it is needed: the recording
/// stays as it was, and there is no second file to delete. Nothing here changes how the person sounds.
/// </summary>
public static class ExampleSound
{
    private const double RumbleHz = 70;
    private const double SpeechDb = -23;
    private const double HighestPeakDb = -3;
    private const double MostGainDb = 12;

    /// <summary>Kept before and after the speech, for a soft first or last sound.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(150);

    public static byte[] Of(VoiceClip clip, MicrophoneSettings settings) =>
        Prepare(File.ReadAllBytes(VoiceRecording.FileOf(clip)), settings);

    /// <summary>Changes with the sound, so the speech server never keeps using an old one.</summary>
    public static string ServerFileName(byte[] wav) =>
        $"folio-my-voice-{Convert.ToHexString(SHA256.HashData(wav))[..12].ToLowerInvariant()}.wav";

    internal static byte[] Prepare(byte[] wav, MicrophoneSettings settings)
    {
        if (!settings.CutRumble && !settings.CutSilence && !settings.EvenLoudness)
        {
            return wav;
        }

        (short[] recorded, int rate) = WavFile.Samples(wav);
        double[] sound = recorded.Select(s => (double)s).ToArray();
        if (settings.CutRumble)
        {
            WithoutRumble(sound, rate);
        }

        if (settings.CutSilence)
        {
            sound = WithoutSilence(sound, rate);
        }

        double gain = settings.EvenLoudness ? Gain(sound, rate) : 1;
        return WavFile.Write(Whole(sound, gain), rate);
    }

    /// <summary>A Butterworth filter of the fourth order: 12 decibels off mains hum at 50 Hz, under 1 off a low voice at 85 Hz.</summary>
    private static void WithoutRumble(double[] sound, int rate)
    {
        foreach (double q in new[] { 0.541196, 1.306563 })
        {
            double w = 2 * Math.PI * RumbleHz / rate;
            double alpha = Math.Sin(w) / (2 * q);
            double cos = Math.Cos(w);
            double a0 = 1 + alpha;
            double b0 = (1 + cos) / 2 / a0;
            double b1 = -(1 + cos) / a0;
            double a1 = -2 * cos / a0;
            double a2 = (1 - alpha) / a0;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < sound.Length; i++)
            {
                double x = sound[i];
                double y = b0 * x + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x, y1, y);
                sound[i] = y;
            }
        }
    }

    /// <summary>Cuts before the first and after the last speech. In a noisy recording it is unclear where that is, so nothing is cut.</summary>
    private static double[] WithoutSilence(double[] sound, int rate)
    {
        List<double> levels = SoundCheck.Levels(Whole(sound, 1), rate).ToList();
        List<double> ordered = levels.Order().ToList();
        double noise = SoundCheck.At(ordered, 0.05);
        double speech = SoundCheck.At(ordered, 0.8);
        if (speech - noise < SoundCheck.SmallestDistanceDb)
        {
            return sound;
        }

        // Speech lasts at least 60 milliseconds. A mouse click is shorter.
        double border = Math.Max(noise + 8, speech - 30);
        bool IsSpeech(int frame) => frame >= 0 && frame + 3 <= levels.Count && levels.Skip(frame).Take(3).All(l => l > border);
        int first = Enumerable.Range(0, levels.Count).FirstOrDefault(IsSpeech, -1);
        int last = Enumerable.Range(0, levels.Count).LastOrDefault(IsSpeech, -1);
        if (first < 0)
        {
            return sound;
        }

        int frame = rate / 50;
        int margin = (int)(Margin.TotalSeconds * rate);
        int start = Math.Max(0, first * frame - margin);
        int end = Math.Min(sound.Length, (last + 3) * frame + margin);

        // Some models refuse a short example, so rather leave some silence at the end, and then at the start.
        int least = Math.Min(sound.Length, (int)(VoiceRecording.ShortestExample.TotalSeconds * rate));
        end = Math.Max(end, Math.Min(sound.Length, start + least));
        start = Math.Min(start, end - least);
        return sound[start..end];
    }

    /// <summary>One gain for the whole recording. Never so much that the sound is cut off or the room becomes loud.</summary>
    private static double Gain(double[] sound, int rate)
    {
        short[] whole = Whole(sound, 1);
        double speech = SoundCheck.At(SoundCheck.Levels(whole, rate).Order().ToList(), 0.8);
        double peak = SoundCheck.Db(SoundCheck.Peak(whole));
        double gain = Math.Min(Math.Min(SpeechDb - speech, MostGainDb), HighestPeakDb - peak);
        return Math.Pow(10, gain / 20);
    }

    private static short[] Whole(double[] sound, double gain) =>
        sound.Select(s => (short)Math.Clamp(Math.Round(s * gain), short.MinValue, short.MaxValue)).ToArray();
}
