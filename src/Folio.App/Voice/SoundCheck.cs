namespace Folio.App.Voice;

/// <summary>
/// Measures how usable a recording is. The limits are rules of thumb: they catch a wrong microphone, a loud
/// voice, or a noisy room, but they do not judge how someone sounds.
/// </summary>
public sealed record SoundCheck(TimeSpan Length, double PeakDb, double SpeechDb, double NoiseDb, bool TooLoud, IReadOnlyList<string> Remarks)
{
    private const double SilentDb = -50;
    private const double SoftDb = -34;
    internal const double SmallestDistanceDb = 18;
    private const string LoudRemark = "Too loud: the sound is cut off. Sit further away or turn the microphone down.";
    private const string SoftRemark = "Soft: sit closer or turn the microphone up.";

    public bool IsSilent => PeakDb < SilentDb;

    public static SoundCheck Of(byte[] wav, string text)
    {
        (short[] samples, int rate) = WavFile.Samples(wav);
        var length = TimeSpan.FromSeconds(samples.Length / (double)rate);
        int peak = Peak(samples);
        bool tooLoud = IsCutOff(samples);
        List<double> levels = Levels(samples, rate).Order().ToList();
        double noise = At(levels, 0.05);
        double speech = At(levels, 0.8);

        var remarks = new List<string>();
        if (tooLoud)
        {
            remarks.Add(LoudRemark);
        }
        else if (speech < SoftDb)
        {
            remarks.Add(SoftRemark);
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

        return new SoundCheck(length, Db(peak), speech, noise, tooLoud, remarks);
    }

    /// <summary>
    /// Advice after a test recording that starts with <paramref name="quiet"/> without speech, so the room can be
    /// measured apart from the voice.
    /// </summary>
    public static string AdviceForTest(byte[] wav, TimeSpan quiet)
    {
        (short[] samples, int rate) = WavFile.Samples(wav);
        if (Db(Peak(samples)) < SilentDb)
        {
            return "Folio hears nothing. Check which microphone is chosen, and whether it is muted.";
        }

        // The click on the button and the start of the microphone are not the room.
        int border = Math.Min(samples.Length, (int)(quiet.TotalSeconds * rate));
        int start = Math.Min(border, rate / 2);
        double noise = At(Levels(samples[start..border], rate).Order().ToList(), 0.5);
        double speech = At(Levels(samples[border..], rate).Order().ToList(), 0.8);
        if (IsCutOff(samples))
        {
            return LoudRemark;
        }

        if (speech < SoftDb)
        {
            return SoftRemark;
        }

        return speech - noise < SmallestDistanceDb
            ? "Your voice is loud enough, but the room is noisy. Close the window, turn off a fan, or sit closer to the microphone."
            : "Good: your voice is loud enough and the room is quiet.";
    }

    /// <summary>One level per 20 milliseconds, in the order of the recording.</summary>
    internal static IEnumerable<double> Levels(short[] samples, int rate)
    {
        int frame = Math.Max(1, rate / 50);
        return samples.Chunk(frame)
            .Where(c => c.Length == frame)
            .Select(c => Db(Math.Sqrt(c.Average(s => (double)s * s))));
    }

    /// <summary>The level that this part of the ordered levels stays under.</summary>
    internal static double At(List<double> ordered, double part) =>
        ordered.Count == 0 ? SilentDb * 2 : ordered[(int)(ordered.Count * part)];

    internal static int Peak(short[] samples) => samples.Length == 0 ? 0 : samples.Max(s => Math.Abs((int)s));

    /// <summary>One loud click is no problem; a flat top over several samples is distortion.</summary>
    private static bool IsCutOff(short[] samples)
    {
        int flat = 0;
        int run = 0;
        foreach (short sample in samples)
        {
            run = Math.Abs((int)sample) >= 32_600 ? run + 1 : 0;
            flat += run == 3 ? 1 : 0;
        }

        return flat >= 3;
    }

    internal static double Db(double level) => 20 * Math.Log10(Math.Max(level, 0.3) / 32_768);
}
