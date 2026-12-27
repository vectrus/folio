using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Folio.App.Help;
using Folio.App.Library;
using Folio.App.Voice;

namespace Folio.App;

/// <summary>The page in Settings where the person records their voice, passage by passage.</summary>
public partial class MyVoicePanel : UserControl
{
    private const string DutchScript =
        "Vanochtend stond ik met een kop koffie aan de werkbank en dacht: hoe weet ik eigenlijk dat dit klopt? " +
        "Je meet iets, je rekent het na, en toch blijft er altijd een stukje over dat je niet begrijpt. " +
        "Dat vind ik geen probleem. Integendeel! Daar wordt het juist interessant. " +
        "Een ster die we vannacht zien, kan al lang zijn uitgedoofd. En wij? Wij kijken gewoon omhoog.";

    private const string EnglishScript =
        "This morning I stood at the workbench with a cup of coffee and wondered: how do I actually know that this is right? " +
        "You measure something, you check the numbers, and still a small part is left that you do not understand. " +
        "I do not mind that. On the contrary! That is where it gets interesting. " +
        "A star that we see tonight may have burned out long ago. And we? We simply look up.";

    /// <summary>A text in the list. Reading it waits until it is chosen.</summary>
    private sealed record Reading(string Title, string Label, Func<Task<string>> Load, VoiceText? Source = null);

    private sealed record ClipRow(VoiceClip Clip, string Detail)
    {
        public string Text => Clip.Text;
    }

    /// <summary>Tests set this to a pretend microphone.</summary>
    internal static Func<IVoiceRecorder>? RecorderFactoryForTests { get; set; }

    private readonly IVoiceRecorder _recorder = RecorderFactoryForTests?.Invoke() ?? new MicrophoneRecorder();
    private readonly SoundPlayer _player = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly VoiceProfileStore _samples = VoiceProfileStore.FromSettings();
    private DateTime _recordingStarted;
    private Reading? _reading;
    private IReadOnlyList<string> _passages = [];
    private int _passage;
    private bool _filling;

    public MyVoicePanel()
    {
        InitializeComponent();
        ConsentText.Text = VoiceRecording.ConsentStatement;
        ServerBox.Text = AppSettings.Load().SpeechServerUrl;
        ServerText.Text = "Folio works with Chatterbox TTS Server, a separate, free program. Press Save to keep a changed address.";
        _timer.Tick += Timer_Tick;
        _filling = true;
        VoiceLanguageCombo.Items.Add("Nederlands");
        VoiceLanguageCombo.Items.Add("English");
        VoiceLanguageCombo.SelectedIndex = 0;
        _filling = false;
        Try(() =>
        {
            ConsentCheck.IsChecked = VoiceRecording.HasConsent;
            FillTexts(LastChosen());
        });
        RefreshAll();
    }

    /// <summary>The address in the box. An address on another computer is refused.</summary>
    internal string ServerAddress
    {
        get
        {
            string address = ServerBox.Text.Trim();
            _ = new SpeechServerClient(address);
            return address.Length == 0 ? SpeechServerClient.DefaultAddress : address;
        }
    }

    internal void ShowLanguage(string language) => VoiceLanguageCombo.SelectedIndex = language == "en" ? 1 : 0;

    private string SpokenLanguage => VoiceLanguageCombo.SelectedIndex == 1 ? "en" : "nl";

    private string Passage => _passage < _passages.Count ? _passages[_passage] : string.Empty;

    // ---- What to read ----

    private void VoiceLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling)
        {
            return;
        }

        StopRecordingWithoutKeeping();
        Try(() => FillTexts(LastChosen()));
        RefreshAll();
    }

    /// <summary>To go on where the person stopped. A file on disk waits until it is chosen, because reading it can take long.</summary>
    private VoiceText? LastChosen() => VoiceRecording.Texts(SpokenLanguage).LastOrDefault() is { Item: not null } last ? last : null;

    /// <summary>The standard text, the person's own texts from Writing style, and documents chosen earlier.</summary>
    private void FillTexts(VoiceText? select)
    {
        string language = SpokenLanguage;
        string script = language == "nl" ? DutchScript : EnglishScript;
        var readings = new List<Reading> { new("Standard text", "Short standard text", () => Task.FromResult(script)) };
        readings.AddRange(VoiceRecording.Texts(language).Reverse().Select(t =>
            new Reading(t.Title, t.Title, () => LoadAsync(t), t)));
        readings.AddRange(_samples.ListSamples(language).Select(s =>
            new Reading(s.Title, s.Title + "  ·  from Writing style", () => Task.FromResult(_samples.ReadSample(language, s)))));

        _filling = true;
        TextCombo.ItemsSource = readings;
        Reading chosen = readings.FirstOrDefault(r => select is not null && r.Source?.IsSame(select) == true) ?? readings[0];
        TextCombo.SelectedItem = chosen;
        _filling = false;
        _ = ShowReadingAsync(chosen);
    }

    private async Task<string> LoadAsync(VoiceText text)
    {
        if (text.Item is { } item)
        {
            LibraryStore store = LibraryStore.FromSettings();
            LibraryItemRef current = LibraryItemSaver.Resolve(store, item)
                ?? throw new InvalidOperationException($"\"{text.Title}\" is no longer in the library.");
            return store.ReadItemMarkdown(current.ProjectId, current.ItemId);
        }

        return (await DocumentPickDialog.ReadFileAsync(Window.GetWindow(this)!, text.FilePath!)).Markdown;
    }

    private void TextCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && TextCombo.SelectedItem is Reading reading)
        {
            StopRecordingWithoutKeeping();
            _ = ShowReadingAsync(reading);
        }
    }

    private async Task ShowReadingAsync(Reading reading)
    {
        _reading = reading;
        _passages = [];
        _passage = 0;
        string? problem = null;
        try
        {
            string text = await reading.Load();
            if (!ReferenceEquals(_reading, reading))
            {
                return;
            }

            _passages = SpeechText.Passages(text);
            _passage = Math.Max(0, NextOpen(from: -1));
            problem = _passages.Count == 0 ? "This text has nothing to read aloud." : null;
        }
        catch (Exception ex)
        {
            CrashLog.Write("MyVoicePanel", ex);
            problem = ex is OperationCanceledException ? "Stopped." : ex.Message;
        }

        if (ReferenceEquals(_reading, reading))
        {
            RefreshPassage();
            if (problem is not null)
            {
                RecordingText.Text = problem;
            }
        }
    }

    private void ChooseText_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new DocumentPickDialog(
            "Choose a text to read",
            "Your own blogs work best: they have your words and your rhythm. Folio skips code, tables, and source lists.",
            several: false,
            openTabs: [])
        {
            Owner = Window.GetWindow(this),
        };
        if (dialog.ShowDialog() == true)
        {
            Choose(dialog.Picked[0]);
        }
    }

    internal void Choose(PickedDocument document) => Try(() =>
    {
        StopRecordingWithoutKeeping();
        var text = new VoiceText(SpokenLanguage, document.Title, document.Library, document.FilePath);
        VoiceRecording.RememberText(text);
        FillTexts(text);
    });

    /// <summary>The first passage after this one that has no recording yet, then from the start. -1 when all are done.</summary>
    private int NextOpen(int from)
    {
        HashSet<string> done = VoiceRecording.Clips(SpokenLanguage).Select(c => c.Text).ToHashSet();
        return Enumerable.Range(1, _passages.Count)
            .Select(step => (from + step) % _passages.Count)
            .Where(i => !done.Contains(_passages[i]))
            .DefaultIfEmpty(-1)
            .First();
    }

    private void GoTo(int passage)
    {
        _player.Stop();
        _passage = Math.Clamp(passage, 0, Math.Max(0, _passages.Count - 1));
        RefreshPassage();
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => GoTo(_passage - 1);

    private void Next_Click(object sender, RoutedEventArgs e) => GoTo(_passage + 1);

    private void NextOpen_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        int next = NextOpen(_passage);
        if (next < 0)
        {
            RecordingText.Text = "Every passage of this text is recorded.";
            return;
        }

        GoTo(next);
    });

    // ---- Recording ----

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder.IsRecording)
        {
            FinishRecording();
            return;
        }

        Try(() =>
        {
            _player.Stop();
            _recorder.Start();
            _recordingStarted = DateTime.UtcNow;
            _timer.Start();
            RecordingText.Text = "Recording…";
        });
        RefreshButtons();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        TimeSpan length = DateTime.UtcNow - _recordingStarted;
        RecordingText.Text = $"Recording… {length.TotalSeconds:0} of at most {VoiceRecording.Longest.TotalSeconds:0} seconds";
        if (length >= VoiceRecording.Longest)
        {
            FinishRecording();
        }
    }

    private void FinishRecording()
    {
        _timer.Stop();
        string? path = null;
        string result = string.Empty;
        bool kept = Try(() =>
        {
            path = _recorder.Stop();
            string? before = VoiceRecording.ExampleFor(SpokenLanguage)?.Id;
            VoiceClip clip = VoiceRecording.Keep(path, SpokenLanguage, Passage, _reading?.Title ?? string.Empty);
            result = $"Kept, {clip.Seconds:0.#} seconds. " + (clip.Remarks.Count == 0
                ? "The sound is good. Play it to be sure, or go to the next one."
                : string.Join(" ", clip.Remarks) + " You can record it again.");
            if (before is null && VoiceRecording.ExampleFor(SpokenLanguage)?.Id == clip.Id)
            {
                result += " This is now the example for this language.";
            }
        });
        if (path is not null)
        {
            Try(() => File.Delete(path));
        }

        if (kept)
        {
            RefreshAll();
            RecordingText.Text = result;
        }
        else
        {
            RefreshButtons();
        }
    }

    /// <summary>For another text, another page, or closing: a half recording is not worth keeping.</summary>
    internal void StopRecordingWithoutKeeping()
    {
        _timer.Stop();
        _recorder.Cancel();
        _player.Stop();
    }

    private void Panel_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_recorder.IsRecording)
        {
            StopRecordingWithoutKeeping();
            RefreshAll();
            RecordingText.Text = "Stopped because you left this page. Nothing was kept.";
        }
        else
        {
            _player.Stop();
        }
    }

    private void PlayFile(VoiceClip? clip)
    {
        if (clip is null)
        {
            return;
        }

        // From memory, so the file can be replaced or deleted while it plays.
        Try(() =>
        {
            _player.Stream = new MemoryStream(File.ReadAllBytes(VoiceRecording.FileOf(clip)));
            _player.Play();
        });
    }

    private void Play_Click(object sender, RoutedEventArgs e) =>
        Try(() => PlayFile(VoiceRecording.FindClip(SpokenLanguage, Passage)));

    // ---- Your recordings ----

    private VoiceClip? SelectedClip => (ClipList.SelectedItem as ClipRow)?.Clip;

    private void ClipList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void PlayClip_Click(object sender, RoutedEventArgs e) => PlayFile(SelectedClip);

    private void UseExample_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedClip is { } clip)
        {
            Try(() => VoiceRecording.UseAsExample(clip));
            RefreshClips();
        }
    }

    private void DeleteClip_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedClip is not { } clip ||
            MessageBox.Show(
                Window.GetWindow(this)!,
                "Delete this recording?\n\n" + clip.Text,
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        _player.Stop();
        Try(() => VoiceRecording.Delete(clip));
        RefreshAll();
    }

    private void DeleteVoice_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(
                Window.GetWindow(this)!,
                "Delete all recordings of your voice from Folio, in both languages?\n\nThe speech server keeps its own copies " +
                "in its reference_audio folder, in files that start with folio-my-voice. Delete those there as well.",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        StopRecordingWithoutKeeping();
        bool deleted = Try(VoiceRecording.DeleteAll);
        if (deleted)
        {
            ConsentCheck.IsChecked = false;
            FillTexts(null);
            RefreshAll();
            RecordingText.Text = "All recordings are deleted from Folio.";
        }
    }

    private void Consent_Click(object sender, RoutedEventArgs e)
    {
        if (ConsentCheck.IsChecked == true)
        {
            ConsentCheck.IsChecked = Try(VoiceRecording.GiveConsent);
        }
        else if (!Try(() =>
                 {
                     if (!VoiceRecording.HasClips)
                     {
                         VoiceRecording.DeleteAll();
                     }
                 }) || VoiceRecording.HasClips)
        {
            // Without the consent the recordings may not stay either.
            DeleteVoice_Click(sender, e);
            ConsentCheck.IsChecked = VoiceRecording.HasConsent;
        }

        RefreshPassage();
    }

    // ---- What the page shows ----

    private void RefreshAll()
    {
        RefreshClips();
        RefreshPassage();
    }

    private void RefreshPassage() => Try(() =>
    {
        ScriptText.Text = Passage;
        VoiceClip? clip = VoiceRecording.FindClip(SpokenLanguage, Passage);
        HashSet<string> done = VoiceRecording.Clips(SpokenLanguage).Select(c => c.Text).ToHashSet();
        ProgressText.Text = _passages.Count == 0
            ? string.Empty
            : $"Passage {_passage + 1} of {_passages.Count} · {_passages.Count(done.Contains)} recorded";
        RecordingText.Text =
            ConsentCheck.IsChecked != true ? "Confirm first that this is your own voice."
            : clip is null ? "Not recorded yet. Use a quiet room."
            : $"Recorded, {clip.Seconds:0.#} seconds. " + string.Join(" ", clip.Remarks);
        RefreshButtons();
    });

    private void RefreshClips() => Try(() =>
    {
        string? selected = SelectedClip?.Id;
        IReadOnlyList<VoiceClip> clips = VoiceRecording.Clips(SpokenLanguage);
        VoiceClip? example = VoiceRecording.ExampleFor(SpokenLanguage);
        List<ClipRow> rows = clips
            .Reverse()
            .Select(c => new ClipRow(c, string.Join(" · ", new[]
            {
                c.Id == example?.Id ? "Example for Read aloud" : null,
                $"{c.Seconds:0.#} seconds",
                c.Title,
                c.Remarks.Count > 0 ? string.Join(" ", c.Remarks) : null,
            }.Where(p => !string.IsNullOrEmpty(p)))))
            .ToList();
        ClipList.ItemsSource = rows;
        ClipList.SelectedItem = rows.FirstOrDefault(r => r.Clip.Id == selected);

        TimeSpan total = TimeSpan.FromSeconds(clips.Sum(c => c.Seconds));
        string name = SpokenLanguage == "nl" ? "Dutch" : "English";
        ClipSummaryText.Text = clips.Count == 0
            ? $"No {name} recordings yet."
            : $"{name}: {clips.Count} {(clips.Count == 1 ? "recording" : "recordings")}, {(int)total.TotalMinutes}:{total.Seconds:00} minutes. " +
              (example is not null
                  ? "Read aloud uses the one marked as example. Choose the one that sounds most like you."
                  : $"Read aloud needs an example of at least {VoiceRecording.ShortestExample.TotalSeconds:0} seconds. Record one, or select one and press Use as example.");
        if (example is null && VoiceRecording.ExampleOrOther(SpokenLanguage) is not null)
        {
            ClipSummaryText.Text += " Until then it uses your other language, which can be heard as an accent.";
        }

        RefreshButtons();
    });

    private void RefreshButtons()
    {
        bool recording = _recorder.IsRecording;
        bool consent = ConsentCheck.IsChecked == true;
        VoiceClip? current = null;
        bool any = false;
        bool readable = Try(() =>
        {
            current = VoiceRecording.FindClip(SpokenLanguage, Passage);
            any = VoiceRecording.HasClips;
        });
        RecordButton.IsEnabled = recording || (consent && Passage.Length > 0);
        RecordButton.Content = recording ? "Stop" : current is null ? "Record" : "Record again";
        PlayButton.IsEnabled = !recording && current is not null;
        PreviousButton.IsEnabled = !recording && _passage > 0;
        NextButton.IsEnabled = !recording && _passage < _passages.Count - 1;
        NextOpenButton.IsEnabled = !recording && _passages.Count > 1;
        ConsentCheck.IsEnabled = VoiceLanguageCombo.IsEnabled = TextCombo.IsEnabled = ChooseTextButton.IsEnabled = !recording;
        PlayClipButton.IsEnabled = DeleteClipButton.IsEnabled = !recording && SelectedClip is not null;
        UseExampleButton.IsEnabled = !recording && SelectedClip?.CanBeExample == true;
        DeleteVoiceButton.IsEnabled = !recording && (any || !readable);
    }

    // ---- Speech server ----

    private async void TestServer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ServerText.Text = "Looking…";
            SpeechServerInfo? info = await new SpeechServerClient(ServerBox.Text).FindAsync();
            ServerText.Text = info is null
                ? "No speech server answers at this address."
                : info.SpeaksDutch
                    ? $"Found ({info.Model}). It speaks Dutch and English."
                    : $"Found ({info.Model}). This model speaks English only; Dutch needs chatterbox-multilingual.";
        }
        catch (Exception ex)
        {
            ServerText.Text = ex.Message;
        }
    }

    private void ServerHelp_Click(object sender, RoutedEventArgs e) => HelpWindow.Open(Window.GetWindow(this)!, "voice");

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("MyVoicePanel", ex);
            RecordingText.Text = ex.Message;
            return false;
        }
    }
}
