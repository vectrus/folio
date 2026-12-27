using System.Runtime.InteropServices;
using Folio.App;
using Folio.App.Voice;

namespace Folio.Tests.Ui;

/// <summary>From the packets of a microphone to a recording, with invented sound.</summary>
public sealed class MicrophoneTests : IDisposable
{
    public MicrophoneTests() => SettingsIsolation.ResetFolder();

    public void Dispose() => SettingsIsolation.ResetFolder();

    [Theory]
    [InlineData(48_000)]
    [InlineData(16_000)]
    [InlineData(44_100)]
    public void Capture_KeepsTheRateOfTheMicrophone(int rate)
    {
        var capture = new VoiceCapture(rate, 1, 32, isFloat: true);
        capture.Add(Floats(Tone(rate, 1, 0.5)), silent: false);
        Assert.Equal(TimeSpan.Zero, capture.Kept);
        Assert.InRange(capture.TakePeakDb(), -6.1, -5.9);
        Assert.Equal(-120, capture.TakePeakDb());

        capture.Keep();
        capture.Add(Floats(Tone(rate, 2, 0.5)), silent: false);
        Assert.Equal(2, capture.Kept.TotalSeconds, 3);
        (short[] samples, int kept) = WavFile.Samples(capture.Finish());
        Assert.Equal(rate, kept);
        Assert.Equal(2 * rate, samples.Length);
        Assert.InRange(samples.Max(), 16_300, 16_400);
        Assert.False(capture.IsKeeping);
        Assert.Throws<InvalidOperationException>(() => capture.Finish());
    }

    [Fact]
    public void Capture_OfSeveralChannels_TakesTheOneWithTheMostSound_AtFullLevel()
    {
        float[] voice = Tone(48_000, 1, 0.8);
        var both = new float[voice.Length * 2];
        for (int i = 0; i < voice.Length; i++)
        {
            both[i * 2] = 0.001f;
            both[i * 2 + 1] = voice[i];
        }

        var capture = new VoiceCapture(48_000, 2, 32, isFloat: true);
        capture.Keep();
        capture.Add(Floats(both), silent: false);
        short[] samples = WavFile.Samples(capture.Finish()).Samples;
        Assert.Equal(48_000, samples.Length);
        Assert.InRange(samples.Max(), 26_000, 26_300);
    }

    [Fact]
    public void Capture_ReadsWholeNumbers_CutsOffWhatIsTooLoud_AndHearsSilenceAsSilence()
    {
        foreach ((int bits, byte[] half) in new (int, byte[])[]
        {
            (16, [0x00, 0xC0]), (24, [0x00, 0x00, 0xC0]), (32, [0x00, 0x00, 0x00, 0xC0]),
        })
        {
            var whole = new VoiceCapture(16_000, 1, bits, isFloat: false);
            whole.Keep();
            whole.Add(half, silent: false);
            whole.Add(half, silent: true);
            Assert.Equal([-16_384, 0], WavFile.Samples(Padded(whole)).Samples.Take(2));
        }

        var loud = new VoiceCapture(16_000, 1, 32, isFloat: true);
        loud.Keep();
        loud.Add(Floats([1.7f, -1.7f, float.NaN]), silent: false);
        Assert.Equal([short.MaxValue, short.MinValue, 0], WavFile.Samples(Padded(loud)).Samples.Take(3));
        Assert.False(VoiceCapture.CanRead(64, isFloat: true));
    }

    [Fact]
    public void Capture_StopsAtTheLongestLength()
    {
        var capture = new VoiceCapture(8_000, 1, 32, isFloat: true);
        capture.Keep();
        for (int i = 0; i < 25; i++)
        {
            capture.Add(Floats(Tone(8_000, 1, 0.5)), silent: false);
        }

        Assert.Equal(VoiceRecording.Longest, capture.Kept);
    }

    [Fact]
    public void Settings_AreKept_AndADamagedFileGivesTheStandardChoices()
    {
        Assert.Equal(new MicrophoneSettings(), MicrophoneSettings.Load());
        Assert.True(new MicrophoneSettings() is { Id: null, CutSilence: true, EvenLoudness: true, CutRumble: false, WithoutWindowsProcessing: false });

        var chosen = new MicrophoneSettings { Id = "x", Name = "Desk microphone", CutRumble = true };
        chosen.Save();
        Assert.Equal(chosen, MicrophoneSettings.Load());

        File.WriteAllText(Path.Combine(AppSettings.SettingsDirectory, "microphone.json"), "{ broken");
        Assert.Equal(new MicrophoneSettings(), MicrophoneSettings.Load());
    }

    [Theory]
    [InlineData(0x80070005, "Privacy")]
    [InlineData(0x88890004, "disconnected")]
    [InlineData(0x8889000A, "Another program")]
    [InlineData(0x80070490, "does not find")]
    public void Problems_AreExplainedInPlainWords(uint code, string words) =>
        Assert.Contains(words, MicrophoneRecorder.Explain(new COMException("raw text", unchecked((int)code))));

    /// <summary>The WAV reader wants at least a few samples.</summary>
    private static byte[] Padded(VoiceCapture capture)
    {
        capture.Add(new byte[64], silent: true);
        return capture.Finish();
    }

    private static float[] Tone(int rate, int seconds, double level) =>
        Enumerable.Range(0, rate * seconds).Select(i => (float)(level * Math.Sin(i * 2 * Math.PI * 200 / rate))).ToArray();

    private static byte[] Floats(float[] samples) => MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
}
