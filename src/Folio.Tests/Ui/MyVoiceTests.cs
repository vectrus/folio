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
        MyVoicePanel.RecorderFactoryForTests = null;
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
        Assert.NotEqual(VoiceRecording.ServerFileName(first), VoiceRecording.ServerFileName(second));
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
            Assert.All(server.Bodies.Skip(1), b => Assert.Contains(VoiceRecording.ServerFileName(clip), b));
            Assert.Equal(2, server.Bodies.Count(b => b.Contains("folio-my-voice")));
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

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>As much text as someone reads in this time.</summary>
    private static string Words(int seconds) => ("Voorlezen " + new string('a', seconds * 14 - 11) + ".")[^(seconds * 14)..];

    private VoiceClip Keep(string language, string text, double seconds, int speech = 9_000, int noise = 20)
    {
        string path = Path.Combine(_root, "take.wav");
        File.WriteAllBytes(path, Sound(seconds, speech, noise));
        return VoiceRecording.Keep(path, language, text, "Test");
    }

    /// <summary>Tones with a short pause every second, over a soft hiss.</summary>
    internal static byte[] Sound(double seconds, int speech = 9_000, int noise = 20)
    {
        const int rate = 44_100;
        var random = new Random(1);
        var data = new byte[(int)(seconds * rate) * 2];
        for (int i = 0; i < data.Length / 2; i++)
        {
            double tone = i % rate < rate * 0.85 ? speech * Math.Sin(i * 2 * Math.PI * 150 / rate) : 0;
            short sample = (short)Math.Clamp(tone + (random.NextDouble() * 2 - 1) * noise, short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(data.AsSpan(i * 2), sample);
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + data.Length);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);
        writer.Flush();
        return stream.ToArray();
    }

    internal sealed class FakeMicrophone : IVoiceRecorder
    {
        public bool IsRecording { get; private set; }
        public void Start() => IsRecording = true;
        public void Cancel() => IsRecording = false;
        public void Dispose() => Cancel();

        public string Stop()
        {
            IsRecording = false;
            string path = Path.Combine(Path.GetTempPath(), $"folio-test-{Guid.NewGuid():N}.wav");
            File.WriteAllBytes(path, Sound(8));
            return path;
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
