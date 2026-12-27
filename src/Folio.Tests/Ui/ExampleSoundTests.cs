using Folio.App.Voice;

namespace Folio.Tests.Ui;

/// <summary>The copy of the example for the speech server, with invented sound.</summary>
public class ExampleSoundTests
{
    private const int Rate = 44_100;
    private static readonly MicrophoneSettings Nothing = new() { CutSilence = false, EvenLoudness = false };

    [Fact]
    public void WithEverythingOff_TheRecordingItselfIsSent()
    {
        byte[] wav = MyVoiceTests.Sound(8);
        Assert.Same(wav, ExampleSound.Prepare(wav, Nothing));
    }

    [Fact]
    public void Silence_IsCut_WithoutSpeechAndWithoutTheClick()
    {
        // 2 seconds of room with a click at the start, 7 of speech, 1.5 of room.
        short[] room = Samples(MyVoiceTests.Sound(2, 0));
        for (int i = 4_000; i < 4_000 + Rate / 50; i++)
        {
            room[i] = (short)(i % 2 == 0 ? 20_000 : -20_000);
        }

        short[] speech = Samples(MyVoiceTests.Sound(6.85));
        short[] end = Samples(MyVoiceTests.Sound(1.5, 0));
        short[] cut = Samples(ExampleSound.Prepare(WavFile.Write([.. room, .. speech, .. end], Rate), Nothing with { CutSilence = true }));

        Assert.InRange(cut.Length / (double)Rate, 6.85, 7.3);
        Assert.InRange(cut.Max(s => Math.Abs((int)s)), 8_900, 9_100);
        Assert.True(cut.AsSpan().IndexOf(speech) >= 0, "Speech was cut.");
    }

    [Fact]
    public void Silence_StaysWhenTheExampleWouldBecomeTooShort_OrTheRoomIsNoisy()
    {
        short[] shortSpeech = [.. Samples(MyVoiceTests.Sound(3, 0)), .. Samples(MyVoiceTests.Sound(2.85)), .. Samples(MyVoiceTests.Sound(1, 0))];
        short[] cut = Samples(ExampleSound.Prepare(WavFile.Write(shortSpeech, Rate), Nothing with { CutSilence = true }));
        Assert.Equal(6, cut.Length / (double)Rate, 2);

        byte[] noisy = MyVoiceTests.TestSound(2, 6, noise: 4_000);
        Assert.Equal(Samples(noisy).Length, Samples(ExampleSound.Prepare(noisy, Nothing with { CutSilence = true })).Length);
    }

    [Theory]
    [InlineData(1_200)]
    [InlineData(9_000)]
    [InlineData(30_000)]
    public void Loudness_GoesToTheSameLevel_AndIsNeverCutOff(int speech)
    {
        SoundCheck check = SoundCheck.Of(ExampleSound.Prepare(MyVoiceTests.Sound(8, speech), Nothing with { EvenLoudness = true }), "Text.");
        Assert.InRange(check.SpeechDb, -23.2, -22.8);
        Assert.False(check.TooLoud);
        Assert.InRange(check.PeakDb, -40, -2.9);
    }

    [Fact]
    public void Loudness_StopsAtAPeak_AndDoesNotBlowUpAnAlmostSilentRecording()
    {
        short[] peaky = Samples(MyVoiceTests.Sound(8, 600));
        peaky[Rate] = 16_000;
        MicrophoneSettings even = Nothing with { EvenLoudness = true };
        Assert.InRange(Samples(ExampleSound.Prepare(WavFile.Write(peaky, Rate), even)).Max(s => Math.Abs((int)s)), 23_000, 23_300);

        SoundCheck soft = SoundCheck.Of(ExampleSound.Prepare(MyVoiceTests.Sound(8, 100, 2), even), "Text.");
        Assert.InRange(soft.PeakDb, -39, -37);
    }

    [Theory]
    [InlineData(50, -13, -11)]
    [InlineData(85, -1.2, 0)]
    [InlineData(200, -0.1, 0.1)]
    [InlineData(3_000, -0.1, 0.1)]
    public void Rumble_GoesAway_AndTheVoiceStays(int hertz, double low, double high)
    {
        foreach (int rate in new[] { 16_000, 48_000 })
        {
            short[] tone = Enumerable.Range(0, rate * 3).Select(i => (short)(10_000 * Math.Sin(i * 2 * Math.PI * hertz / rate))).ToArray();
            short[] filtered = Samples(ExampleSound.Prepare(WavFile.Write(tone, rate), Nothing with { CutRumble = true }));
            Assert.InRange(Power(filtered[rate..]) - Power(tone[rate..]), low, high);
        }
    }

    [Fact]
    public void AChangedSetting_GivesAnotherNameOnTheServer()
    {
        byte[] wav = MyVoiceTests.TestSound(1, 8);
        string[] names = new[] { Nothing, new MicrophoneSettings(), new MicrophoneSettings { CutRumble = true } }
            .Select(s => ExampleSound.ServerFileName(ExampleSound.Prepare(wav, s))).ToArray();
        Assert.Equal(3, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches("^folio-my-voice-[0-9a-f]{12}\\.wav$", n));
    }

    private static short[] Samples(byte[] wav) => WavFile.Samples(wav).Samples;

    private static double Power(short[] samples) => 10 * Math.Log10(samples.Average(s => (double)s * s));
}
