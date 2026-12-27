namespace Folio.App.Voice;

/// <summary>
/// Measures how usable a recording is. The limits are rules of thumb: they catch a wrong microphone, a loud
/// voice, or a noisy room, but they do not judge how someone sounds.
/// </summary>
public sealed record SoundCheck(TimeSpan Length, double PeakDb, double SpeechDb, double NoiseDb, bool TooLoud, IReadOnlyList<string> Remarks)
{
    private const double SilentDb = -50;
    private const double SoftDb = -34;
    private const double SmallestDistanceDb = 18;

    public bool IsSilent => PeakDb < SilentDb;

    public static SoundCheck Of(byte[] wav, string text)
    {
        (short[] samples, int rate) = WavFile.Samples(wav);
        var length = TimeSpan.FromSeconds(samples.Length / (double)rate);
        int peak = samples.Length == 0 ? 0 : samples.Max(s => Math.Abs((int)s));

        // One loud click is no problem; a flat top over several samples is distortion.
        int flat = 0;
        int run = 0;
        foreach (short sample in samples)
        {
            run = Math.Abs((int)sample) >= 32_600 ? run + 1 : 0;
            flat += run == 3 ? 1 : 0;
        }

        int frame = Math.Max(1, rate / 50);
        List<double> levels = samples.Chunk(frame)
            .Where(c => c.Length == frame)
            .Select(c => Db(Math.Sqrt(c.Average(s => (double)s * s))))
            .Order()
            .ToList();
        double noise = levels.Count == 0 ? SilentDb * 2 : levels[levels.Count / 20];
        double speech = levels.Count == 0 ? SilentDb * 2 : levels[levels.Count * 8 / 10];

        var remarks = new List<string>();
        if (flat >= 3)
        {
            remarks.Add("Too loud: the sound is cut off. Sit further away or turn the microphone down.");
        }
        else if (speech < SoftDb)
        {
            remarks.Add("Soft: sit closer or turn the microphone up.");
        }

        if (speech - noise < SmallestDistanceDb)
        {
            remarks.Add("Background noise, or no pause at all. Try a quieter room.");
        }

        double perSecond = text.Length / Math.Max(0.1, length.TotalSeconds);
        if (length >= VoiceRecording.Longest - TimeSpan.FromMilliseconds(300))
        {
            remarks.Add($"Stopped at {VoiceRecording.Longest.TotalSeconds:0} seconds, so the end may be missing.");
        }
        else if (perSecond > 25)
        {
            remarks.Add("Short for this text. Did you read all of it?");
        }
        else if (perSecond < 6)
        {
            remarks.Add("Long for this text. Leave out long pauses.");
        }

        return new SoundCheck(length, Db(peak), speech, noise, flat >= 3, remarks);
    }

    private static double Db(double level) => 20 * Math.Log10(Math.Max(level, 0.3) / 32_768);
}
