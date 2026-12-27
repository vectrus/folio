using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using Folio.App;
using Folio.App.Library;
using Folio.App.Voice;

namespace Folio.Tests.Ui;

/// <summary>Recording one's own voice, with a pretend microphone and invented sound.</summary>
public sealed class MyVoiceTests : IDisposable
{
    private readonly string _root = WpfTestHost.TempFolder("Folio-myvoice-");
    private readonly FakeMicrophone _microphone = new();

    public MyVoiceTests()
    {
        SettingsIsolation.ResetFolder();
        VoiceRecording.DeleteAll();
        var settings = AppSettings.Load();
        settings.LibraryRootPath = _root;
        settings.Save();
        MyVoicePanel.RecorderFactoryForTests = () => _microphone;
    }

    public void Dispose()
    {
        MyVoicePanel.RecorderFactoryForTests = SettingsIsolation.NoMicrophone;
        VoiceRecording.DeleteAll();
        SettingsIsolation.ResetFolder();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Recording_NeedsConsent_Sound_AndSomeLength()
    {
        Assert.Throws<InvalidOperationException>(() => Keep("nl", "Zin.", 8));
        VoiceRecording.GiveConsent();
        Assert.Throws<InvalidOperationException>(() => Keep("nl", "Zin.", 1));
        Assert.Throws<InvalidOperationException>(() => Keep("nl", "Zin.", 8, speech: 0, noise: 0));
        Assert.False(VoiceRecording.HasClips);
        Assert.False(VoiceRecording.IsReady);
    }

    [Fact]
    public void FirstGoodLongRecording_IsTheExample_PerLanguage()
    {
        VoiceRecording.GiveConsent();
        Keep("nl", "Kort.", 3);
        Assert.Null(VoiceRecording.ExampleFor("nl"));
        VoiceClip dutch = Keep("nl", Words(8), 8);
        VoiceClip later = Keep("nl", Words(9), 9);
        Assert.Equal(dutch.Id, VoiceRecording.ExampleFor("nl")!.Id);

        Assert.Null(VoiceRecording.ExampleFor("en"));
        Assert.Equal(dutch.Id, VoiceRecording.ExampleOrOther("en")!.Id);
        VoiceClip english = Keep("en", Words(8), 8);
        Assert.Equal(english.Id, VoiceRecording.ExampleOrOther("en")!.Id);

        VoiceRecording.UseAsExample(later);
        Assert.Equal(later.Id, VoiceRecording.ExampleFor("nl")!.Id);
        VoiceRecording.Delete(later);
        Assert.False(File.Exists(VoiceRecording.FileOf(later)));
        Assert.Equal(dutch.Id, VoiceRecording.ExampleFor("nl")!.Id);
        Assert.Throws<InvalidOperationException>(() => VoiceRecording.UseAsExample(VoiceRecording.FindClip("nl", "Kort.")!));
    }

    [Fact]
    public void RecordingAgain_ReplacesTheOldOne_AndStaysTheExample()
    {
        VoiceRecording.GiveConsent();
        VoiceClip first = Keep("nl", Words(8), 8);
        VoiceClip second = Keep("nl", Words(8), 7);
        Assert.Equal(second.Id, Assert.Single(VoiceRecording.Clips("nl")).Id);
        Assert.False(File.Exists(VoiceRecording.FileOf(first)));
        Assert.Equal(second.Id, VoiceRecording.ExampleFor("nl")!.Id);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public void AFileThatSomeoneElsePutsThere_IsNotUsed_AndDeleteAllRemovesEverything()
    {
        VoiceRecording.GiveConsent();
        VoiceClip clip = Keep("nl", Words(8), 8);
        File.WriteAllBytes(VoiceRecording.FileOf(clip), Sound(9));
        Assert.False(VoiceRecording.IsReady);

        VoiceRecording.DeleteAll();
        Assert.False(VoiceRecording.HasConsent);
        Assert.Empty(Directory.GetFiles(VoiceRecording.Folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ADamagedList_IsReported_AndNotReplacedByAnEmptyOne()
    {
        VoiceRecording.GiveConsent();
        Keep("nl", Words(8), 8);
        string list = Path.Combine(VoiceRecording.Folder, "recordings.json");
        File.WriteAllText(list, "{ broken");
        Assert.False(VoiceRecording.IsReady);
        Assert.Throws<InvalidOperationException>(VoiceRecording.GiveConsent);
        Assert.Equal("{ broken", File.ReadAllText(list));
    }

    [Fact]
    public void SoundCheck_NamesWhatIsWrong()
    {
        string text = Words(8);
        Assert.Empty(SoundCheck.Of(Sound(8), text).Remarks);
        Assert.Contains("Too loud", Assert.Single(SoundCheck.Of(Sound(8, speech: 90_000), text).Remarks));
        Assert.Contains("Soft", Assert.Single(SoundCheck.Of(Sound(8, speech: 500, noise: 5), text).Remarks));
        Assert.Contains("noise", Assert.Single(SoundCheck.Of(Sound(8, noise: 4_000), text).Remarks));
        Assert.Contains("Did you read all", Assert.Single(SoundCheck.Of(Sound(3), text).Remarks));
        Assert.Contains("long pauses", Assert.Single(SoundCheck.Of(Sound(15), "Een kort zinnetje.").Remarks));
    }

    [Fact]
    public void Passages_FitOneRecording_AndLoseNoWords()
    {
        string text = "# De maan\n\nKort. Nog een korte zin. " +
            string.Concat(Enumerable.Range(1, 12).Select(i => $"Dit is zin {i}, met een bijzin die nog even doorgaat. ")) +
            "\n\n" + string.Join(", ", Enumerable.Range(1, 80).Select(i => "woord" + i)) + ".";
        IReadOnlyList<string> passages = SpeechText.Passages(text);
        Assert.All(passages, p => Assert.InRange(p.Length, 1, 200));
        Assert.StartsWith("De maan. Kort. Nog een korte zin.", passages[0]);
        Assert.Equal(
            string.Concat(SpeechText.Paragraphs(text)).Replace(" ", ""),
            string.Concat(passages).Replace(" ", ""));
    }

    [Fact]
    public async Task ReadAloud_SendsTheExampleOfTheChosenLanguage()
    {
        VoiceRecording.GiveConsent();
        VoiceClip dutch = Keep("nl", Words(8), 8);
        VoiceClip english = Keep("en", Words(8), 9);
        foreach (var (language, clip) in new[] { ("nl", dutch), ("en", english) })
        {
            var server = new FakeServer();
            string path = await ReadAloudService.ReadWithOwnVoiceAsync(
                "Een tekst om voor te lezen.", language, new SpeechServerClient(null, new HttpClient(server)));
            File.Delete(path);
            string name = ExampleSound.ServerFileName(ExampleSound.Of(clip, new MicrophoneSettings()));
            Assert.All(server.Bodies.Skip(1), b => Assert.Contains(name, b));
            Assert.Equal(2, server.Bodies.Count(b => b.Contains("folio-my-voice")));

            // The copy was changed, the recording was not.
            Assert.Equal(Sound(clip.Seconds), File.ReadAllBytes(VoiceRecording.FileOf(clip)));
        }
    }

    [Fact]
    public void SettingsPage_RecordsABlogPassageByPassage_AndGoesOnLater()
    {
        var store = LibraryStore.FromSettings();
        var project = store.CreateProject("Blogs");
        string blog = string.Join("\n\n", Enumerable.Range(1, 3).Select(i => $"Alinea {i}. " + Words(8)));
        LibraryItem item = store.AddMarkdownItem(project.Id, "Een dagje geen AI", blog, LibraryItemKind.Blog);

        WpfTestHost.RunSta(() =>
        {
            var window = new SettingsWindow();
            window.ShowMyVoice("nl");
            MyVoicePanel page = window.MyVoiceForTests;
            Assert.False(page.RecordButton.IsEnabled);
            page.ConsentCheck.IsChecked = true;
            Click(page.ConsentCheck);
            page.Choose(new PickedDocument("Een dagje geen AI", blog, new LibraryItemRef(project.Id, item.Id)));
            Assert.StartsWith("Alinea 1.", page.ScriptText.Text);
            Assert.StartsWith("Passage 1 of 3 · 0 recorded", page.ProgressText.Text);

            Click(page.RecordButton);
            Assert.Equal("Stop", page.RecordButton.Content);
            Assert.False(page.NextButton.IsEnabled);
            Click(page.RecordButton);
            Assert.Contains("The sound is good", page.RecordingText.Text);
            Assert.Contains("now the example", page.RecordingText.Text);
            Assert.Single(page.ClipList.Items);

            // Half a recording is dropped when the window closes.
            Click(page.NextButton);
            Click(page.RecordButton);
            window.Close();
            Assert.False(_microphone.IsRecording);

            var again = new SettingsWindow();
            again.ShowMyVoice("nl");
            Assert.StartsWith("Alinea 2.", again.MyVoiceForTests.ScriptText.Text);
            Assert.StartsWith("Passage 2 of 3 · 1 recorded", again.MyVoiceForTests.ProgressText.Text);
            again.MyVoiceForTests.ShowLanguage("en");
            Assert.Empty(again.MyVoiceForTests.ClipList.Items);
            again.Close();
        });

        VoiceClip clip = Assert.Single(VoiceRecording.Clips("nl"));
        Assert.StartsWith("Alinea 1.", clip.Text);
        Assert.Equal("Een dagje geen AI", clip.Title);
    }

    [Fact]
    public void SettingsPage_KeepsTheServerAddress_OnlyOnThisComputer()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new SettingsWindow();
            window.MyVoiceForTests.ServerBox.Text = "https://voices.example.com";
            Assert.Throws<InvalidOperationException>(window.PersistFromUi);
            window.MyVoiceForTests.ServerBox.Text = "http://localhost:9004";
            window.PersistFromUi();
            window.Close();
        });
        Assert.Equal("http://localhost:9004", AppSettings.Load().SpeechServerUrl);
    }

    [Fact]
    public void Microphone_IsChosen_AndAMissingOneIsNamed_NotReplaced()
    {
        VoiceRecording.GiveConsent();
        OnPage(page =>
        {
            Assert.Equal("Windows default (Built-in microphone)", Label(page));
            Assert.False(_microphone.IsListening);
            page.MicrophoneCombo.SelectedIndex = 2;
            Assert.Equal("Travel headset", MicrophoneSettings.Load().Name);
            Assert.Contains("telephone quality", page.MicrophoneText.Text);

            _microphone.Connected.RemoveAll(m => m.Id == FakeMicrophone.Headset);
            page.RefreshMicrophones();
            Assert.Equal("Travel headset (not connected)", Label(page));
            Assert.Contains("Travel headset is not connected", page.MicrophoneText.Text);
            Assert.False(page.RecordButton.IsEnabled);
            Assert.False(page.ListenButton.IsEnabled);
            Assert.False(page.LevelSlider.IsEnabled);
        });

        // Also the next time, and it comes back by itself.
        OnPage(page =>
        {
            Assert.Equal("Travel headset (not connected)", Label(page));
            _microphone.Connected.Add(new Microphone(FakeMicrophone.Headset, "Travel headset", 48_000, false));
            page.RefreshMicrophones();
            Assert.Equal("Travel headset", Label(page));
            Assert.Equal(Visibility.Collapsed, page.MicrophoneText.Visibility);
            Click(page.RecordButton);
            Assert.Equal(FakeMicrophone.Headset, _microphone.Used!.Id);

            page.StopRecordingWithoutKeeping();
            page.MicrophoneCombo.SelectedIndex = 0;
            Assert.Null(MicrophoneSettings.Load().Id);
            _microphone.Connected.Clear();
            page.RefreshMicrophones();
            Assert.Contains("finds no microphone", page.MicrophoneText.Text);
            Assert.False(page.RecordButton.IsEnabled);
        });
    }

    [Fact]
    public void Level_IsShownInWords_OnlyAfterAsking()
    {
        OnPage(page =>
        {
            Assert.False(_microphone.IsListening);
            Assert.Equal("Not checked", page.SetupLevelText.Text);
            Click(page.ListenButton);
            Assert.True(_microphone.IsListening);
            foreach (var (db, words) in new[] { (-60.0, "Say something"), (-30.0, "Too soft"), (-10.0, "Good"), (0.0, "Too loud") })
            {
                _microphone.PeakDb = db;
                page.Tick();
                Assert.Equal(words, page.SetupLevelText.Text);
            }

            // A short silence between words does not change the verdict.
            _microphone.PeakDb = -60;
            page.Tick();
            Assert.Equal("Too loud", page.SetupLevelText.Text);

            // Another choice moves the meter to that microphone.
            page.MicrophoneCombo.SelectedIndex = 2;
            Assert.Equal(FakeMicrophone.Headset, _microphone.Used!.Id);
            Assert.True(_microphone.IsListening);
            Click(page.ListenButton);
            Assert.False(_microphone.IsListening);
            Assert.Equal("Not checked", page.SetupLevelText.Text);
        });
    }

    [Fact]
    public void Level_InWords_AgreesWithTheCheckAfterwards()
    {
        foreach (var (speech, level, remark) in new[]
        {
            (500, VoiceLevel.TooSoft, "Soft"), (9_000, VoiceLevel.Good, null), (90_000, VoiceLevel.TooLoud, "Too loud"),
        })
        {
            byte[] wav = Sound(8, speech, noise: 5);
            double peak = 20 * Math.Log10(WavFile.Samples(wav).Samples.Max(s => Math.Abs((int)s)) / 32_768.0);
            Assert.Equal(level, VoiceLevels.Of(peak));
            Assert.Equal(remark is not null, SoundCheck.Of(wav, Words(8)).Remarks.Any(r => r.StartsWith(remark ?? "", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void WindowsLevel_ChangesOnlyWithTheSlider_AndCanBePutBack()
    {
        VoiceRecording.GiveConsent();
        OnPage(page =>
        {
            Click(page.ListenButton);
            Click(page.RecordButton);
            Click(page.RecordButton);
            page.MicrophoneCombo.SelectedIndex = 2;
            page.MicrophoneCombo.SelectedIndex = 0;
            _microphone.Levels[FakeMicrophone.BuiltIn] = new MicrophoneLevel(0.5, false);
            page.RefreshMicrophones();
            Assert.Equal(50, page.LevelSlider.Value, 3);
            Assert.Empty(_microphone.LevelsSet);
            Assert.Equal(Visibility.Collapsed, page.PutBackButton.Visibility);

            page.LevelSlider.Value = 70;
            page.LevelSlider.Value = 80;
            Assert.Equal([0.7, 0.8], _microphone.LevelsSet);
            Assert.Equal("80 of 100", page.LevelValueText.Text);
            Click(page.PutBackButton);
            Assert.Equal(0.5, _microphone.LevelOf(FakeMicrophone.BuiltIn).Value, 6);
            Assert.Equal(50, page.LevelSlider.Value, 3);
            Assert.Equal(Visibility.Collapsed, page.PutBackButton.Visibility);

            _microphone.Levels[FakeMicrophone.BuiltIn] = new MicrophoneLevel(0.5, true);
            page.RefreshMicrophones();
            Assert.Contains("muted", page.MicrophoneText.Text);
        });
    }

    [Fact]
    public void AMicrophoneThatDisappears_LeavesNoRecording_AndSaysWhy()
    {
        VoiceRecording.GiveConsent();
        OnPage(page =>
        {
            Click(page.RecordButton);
            page.Tick();
            Assert.Contains("Starting the microphone", page.RecordingText.Text);
            Assert.Equal(Visibility.Visible, page.RecordingLevel.Visibility);
            _microphone.Recorded = TimeSpan.FromSeconds(3);
            page.Tick();
            Assert.Contains("3 of at most 20 seconds", page.RecordingText.Text);
            _microphone.Problem = "The microphone was disconnected.";
            page.Tick();
            Assert.Equal("The microphone was disconnected. Nothing was kept.", page.RecordingText.Text);
            Assert.Contains("disconnected", page.MicrophoneText.Text);
            Assert.False(_microphone.IsListening);
            Assert.Equal("Record", page.RecordButton.Content);
            Assert.False(VoiceRecording.HasClips);

            // The longest recording stops by itself.
            Click(page.RecordButton);
            _microphone.Recorded = VoiceRecording.Longest;
            page.Tick();
            Assert.False(_microphone.IsRecording);
            Assert.True(VoiceRecording.HasClips);
        });
    }

    [Fact]
    public void TestRecording_GivesAdvice_AndIsNeverKept()
    {
        string[] tempBefore = Directory.GetFiles(Path.GetTempPath(), "folio-*.wav");
        OnPage(page =>
        {
            Assert.False(page.TestRecordingButton.IsEnabled);
            page.ConsentCheck.IsChecked = true;
            Click(page.ConsentCheck);
            Assert.True(page.TestRecordingButton.IsEnabled);

            _microphone.Hears = TestSound(2, 6);
            Click(page.TestRecordingButton);
            Assert.False(page.RecordButton.IsEnabled);
            Assert.Equal("Record", page.RecordButton.Content);
            _microphone.Recorded = TimeSpan.FromSeconds(1);
            page.Tick();
            Assert.Contains("Stay quiet", page.TestText.Text);
            _microphone.Recorded = TimeSpan.FromSeconds(4);
            page.Tick();
            Assert.Contains("Now say something", page.TestText.Text);
            _microphone.Recorded = TimeSpan.FromSeconds(8);
            page.Tick();
            Assert.StartsWith("Good", page.TestText.Text);
            Assert.False(_microphone.IsListening);
            Assert.Equal(Visibility.Visible, page.HearTestButton.Visibility);
            Assert.True(page.RecordButton.IsEnabled);
            Assert.False(VoiceRecording.HasClips);
            Assert.Empty(page.ClipList.Items);

            // Stopping halfway, a lost microphone, and leaving the page each leave nothing to hear.
            Click(page.TestRecordingButton);
            Click(page.TestRecordingButton);
            Assert.Equal("Stopped.", page.TestText.Text);
            Assert.Equal(Visibility.Collapsed, page.HearTestButton.Visibility);
            Click(page.TestRecordingButton);
            _microphone.Problem = "The microphone was disconnected.";
            page.Tick();
            Assert.Equal("The test stopped.", page.TestText.Text);
            Assert.Contains("disconnected", page.MicrophoneText.Text);
            Assert.DoesNotContain("disconnected", page.RecordingText.Text);
        });
        Assert.Empty(Directory.GetFiles(VoiceRecording.Folder, "*.wav", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "folio-*.wav").Except(tempBefore));
    }

    [Fact]
    public void TestRecording_NamesWhatIsWrong()
    {
        TimeSpan quiet = TimeSpan.FromSeconds(2);
        Assert.StartsWith("Good", SoundCheck.AdviceForTest(TestSound(2, 6), quiet));
        Assert.StartsWith("Soft", SoundCheck.AdviceForTest(TestSound(2, 6, speech: 500, noise: 5), quiet));
        Assert.StartsWith("Too loud", SoundCheck.AdviceForTest(TestSound(2, 6, speech: 90_000), quiet));
        Assert.Contains("room is noisy", SoundCheck.AdviceForTest(TestSound(2, 6, noise: 4_000), quiet));
        Assert.Contains("hears nothing", SoundCheck.AdviceForTest(TestSound(2, 6, speech: 0, noise: 0), quiet));
    }

    /// <summary>First only the room, then speech.</summary>
    internal static byte[] TestSound(double quiet, double speaking, int speech = 9_000, int noise = 20)
    {
        (short[] room, int rate) = WavFile.Samples(Sound(quiet, 0, noise));
        return WavFile.Write([.. room, .. WavFile.Samples(Sound(speaking, speech, noise)).Samples], rate);
    }

    [Fact]
    public void MoreSoundSettings_AreKeptAtOnce_AndUsedForTheNextRecording()
    {
        VoiceRecording.GiveConsent();
        OnPage(page =>
        {
            Assert.False(page.MoreSoundExpander.IsExpanded);
            Assert.False(page.HearExampleButton.IsEnabled);
            Assert.True(page.SilenceCheck.IsChecked);
            Assert.True(page.LoudnessCheck.IsChecked);
            Assert.False(page.RumbleCheck.IsChecked);
            page.RawCheck.IsChecked = true;
            page.RumbleCheck.IsChecked = true;
            Click(page.RawCheck);
            Click(page.RecordButton);
            Assert.True(_microphone.Used!.WithoutWindowsProcessing);
            Assert.False(page.RawCheck.IsEnabled);
            Click(page.RecordButton);
            Assert.True(page.HearExampleButton.IsEnabled);
        });
        OnPage(page => Assert.True(page.RawCheck.IsChecked == true && page.RumbleCheck.IsChecked == true));
        Assert.True(MicrophoneSettings.Load() is { WithoutWindowsProcessing: true, CutRumble: true, CutSilence: true });
    }

    private static string Label(MyVoicePanel page) =>
        (string)page.MicrophoneCombo.SelectedItem.GetType().GetProperty("Label")!.GetValue(page.MicrophoneCombo.SelectedItem)!;

    /// <summary>The page without a visible window, as it is right after opening.</summary>
    private static void OnPage(Action<MyVoicePanel> test) => WpfTestHost.RunSta(() =>
    {
        var window = new SettingsWindow();
        window.ShowMyVoice("nl");
        window.MyVoiceForTests.RefreshMicrophones();
        test(window.MyVoiceForTests);
        window.Close();
    });

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>As much text as someone reads in this time.</summary>
    private static string Words(int seconds) => ("Voorlezen " + new string('a', seconds * 14 - 11) + ".")[^(seconds * 14)..];

    private VoiceClip Keep(string language, string text, double seconds, int speech = 9_000, int noise = 20)
    {
        return VoiceRecording.Keep(Sound(seconds, speech, noise), language, text, "Test");
    }

    /// <summary>Tones with a short pause every second, over a soft hiss.</summary>
    internal static byte[] Sound(double seconds, int speech = 9_000, int noise = 20)
    {
        const int rate = 44_100;
        var random = new Random(1);
        var samples = new short[(int)(seconds * rate)];
        for (int i = 0; i < samples.Length; i++)
        {
            double tone = i % rate < rate * 0.85 ? speech * Math.Sin(i * 2 * Math.PI * 150 / rate) : 0;
            samples[i] = (short)Math.Clamp(tone + (random.NextDouble() * 2 - 1) * noise, short.MinValue, short.MaxValue);
        }

        return WavFile.Write(samples, rate);
    }

    internal sealed class FakeMicrophone : IVoiceRecorder
    {
        public const string BuiltIn = "id-built-in";
        public const string Headset = "id-headset";
        private bool _stayOpen;

        public List<Microphone> Connected { get; } =
        [
            new(BuiltIn, "Built-in microphone", 48_000, true),
            new(Headset, "Travel headset", 16_000, false),
        ];

        public Dictionary<string, MicrophoneLevel> Levels { get; } = new()
        {
            [BuiltIn] = new(0.6, false),
            [Headset] = new(0.9, false),
        };

        public List<double> LevelsSet { get; } = [];
        public MicrophoneSettings? Used { get; private set; }
        public byte[] Hears { get; set; } = Sound(8);
        public double PeakDb { get; set; } = -10;
        public bool IsListening { get; private set; }
        public bool IsRecording { get; private set; }
        public TimeSpan Recorded { get; set; }
        public string? Problem { get; set; }

        public IReadOnlyList<Microphone> Microphones() => Connected.ToList();
        public MicrophoneLevel LevelOf(string microphoneId) => Levels[microphoneId];
        public double TakePeakDb() => PeakDb;

        public void SetLevel(string microphoneId, double value)
        {
            Levels[microphoneId] = Levels[microphoneId] with { Value = value };
            LevelsSet.Add(value);
        }

        public void Listen(MicrophoneSettings settings)
        {
            Used = settings;
            IsListening = _stayOpen = true;
        }

        public void Start(MicrophoneSettings settings)
        {
            Used = settings;
            Recorded = TimeSpan.Zero;
            IsListening = IsRecording = true;
        }

        public void Cancel()
        {
            IsListening = IsRecording = _stayOpen = false;
            Problem = null;
        }

        public void Dispose() => Cancel();

        public byte[] Stop()
        {
            IsRecording = false;
            IsListening = _stayOpen;
            return Hears;
        }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? string.Empty : Encoding.Latin1.GetString(await request.Content.ReadAsByteArrayAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.AbsolutePath switch
                {
                    "/api/model-info" => new StringContent("{\"type\":\"multilingual\",\"supported_languages\":{\"nl\":\"Dutch\"}}"),
                    "/tts" => new ByteArrayContent(Sound(1)),
                    _ => new StringContent("{}"),
                },
            };
        }
    }
}
