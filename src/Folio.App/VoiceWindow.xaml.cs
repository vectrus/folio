using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Folio.App.Ai;
using Folio.App.Help;
using Folio.App.Ingest;
using Folio.App.Theme;
using Folio.App.Voice;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>Where the person sets how drafts sound on paper, and records the voice that reads them aloud.</summary>
public partial class VoiceWindow : Window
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

    private readonly VoiceProfileStore _store = VoiceProfileStore.FromSettings();
    private readonly MicrophoneRecorder _recorder = new();
    private readonly MediaPlayer _player = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private DateTime _recordingStarted;
    private CancellationTokenSource? _cts;
    private string _savedProfile = string.Empty;
    private string _shownLanguage = "nl";
    private bool _ready;

    public VoiceWindow(string language = "nl", bool showVoice = false)
    {
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        var settings = AppSettings.Load();
        ModelPairUi.FillSlotCombo(ModelCombo, settings, settings.BlogPair().Primary);
        LanguageCombo.Items.Add("Nederlands");
        LanguageCombo.Items.Add("English");
        _shownLanguage = BlogVoice.IsDutch(language) ? "nl" : "en";
        LanguageCombo.SelectedIndex = _shownLanguage == "nl" ? 0 : 1;
        ServerBox.Text = settings.SpeechServerUrl;
        ServerText.Text = "Folio works with Chatterbox TTS Server. It is a separate, free program.";
        ConsentText.Text = VoiceRecording.ConsentStatement;
        ConsentCheck.IsChecked = VoiceRecording.IsReady;
        _timer.Tick += Timer_Tick;
        _ready = true;
        Tabs.SelectedIndex = showVoice ? 1 : 0;
        ShowLanguage();
        RefreshRecording();
        ModelCombo.SelectionChanged += (_, _) => RefreshDestination();
        RefreshDestination();
    }

    // ---- Writing style ----

    private void ShowLanguage()
    {
        ProfileBox.Text = _store.LoadProfile(_shownLanguage);
        _savedProfile = ProfileBox.Text;
        ScriptText.Text = _shownLanguage == "nl" ? DutchScript : EnglishScript;
        RefreshSamples();
    }

    private void RefreshSamples()
    {
        var samples = _store.ListSamples(_shownLanguage);
        SampleList.ItemsSource = samples;
        SuggestButton.IsEnabled = samples.Count > 0 && ModelCombo.Items.Count > 0 && _cts is null;
    }

    private void RefreshDestination()
    {
        var settings = AppSettings.Load();
        ModelSlot slot = ModelPairUi.SelectedSlot(ModelCombo);
        DestinationText.Text = ModelCombo.Items.Count == 0
            ? "Add a model in Settings to get a suggestion."
            : "A suggestion sends parts of these texts to " + settings.DescribeDestination(new ModelPair(slot, slot)) + ".";
    }

    private bool ConfirmProfileChange()
    {
        if (ProfileBox.Text == _savedProfile)
        {
            return true;
        }

        MessageBoxResult answer = MessageBox.Show(
            this,
            "Save the changes to this voice profile?",
            "Folio",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => SaveProfile(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        string chosen = LanguageCombo.SelectedIndex == 1 ? "en" : "nl";
        if (!_ready || chosen == _shownLanguage)
        {
            return;
        }

        if (!ConfirmProfileChange())
        {
            LanguageCombo.SelectedIndex = _shownLanguage == "nl" ? 0 : 1;
            return;
        }

        _shownLanguage = chosen;
        ShowLanguage();
    }

    private bool SaveProfile()
    {
        try
        {
            _store.SaveProfile(_shownLanguage, ProfileBox.Text);
            ProfileBox.Text = _store.LoadProfile(_shownLanguage);
            _savedProfile = ProfileBox.Text;
            StatusText.Text = "Profile saved. The next blog draft uses it.";
            return true;
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
            return false;
        }
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e) => SaveProfile();

    private void ResetProfile_Click(object sender, RoutedEventArgs e)
    {
        ProfileBox.Text = BlogVoice.DefaultProfile(_shownLanguage);
        StatusText.Text = "This is the shipped profile. Save it to use it.";
    }

    private async void AddSampleFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add your own texts",
            Filter = "Documents|*.md;*.markdown;*.txt;*.docx;*.pdf|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        foreach (string path in dialog.FileNames)
        {
            try
            {
                StatusText.Text = $"Reading {Path.GetFileName(path)}…";
                string text;
                if (DocumentIngestService.IsImportableExtension(path))
                {
                    DocumentIngestResult result = await DocumentIngestService.IngestAsync(path);
                    text = result.Success && result.Markdown is not null
                        ? result.Markdown
                        : throw new InvalidOperationException(result.ErrorMessage ?? "This file holds no text.");
                }
                else
                {
                    text = MarkdownFileReader.DecodeText(await File.ReadAllBytesAsync(path));
                }

                _store.AddSample(_shownLanguage, Path.GetFileNameWithoutExtension(path), text);
                StatusText.Text = $"Added {Path.GetFileName(path)}.";
            }
            catch (Exception ex)
            {
                ShowProblem(ex);
            }
        }

        RefreshSamples();
    }

    private void AddSampleText_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddTextSourceDialog { Owner = this, Title = "Add your own text" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            _store.AddSample(_shownLanguage, dialog.ResultTitle, dialog.ResultMarkdown);
            StatusText.Text = "Text added.";
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }

        RefreshSamples();
    }

    private void RemoveSample_Click(object sender, RoutedEventArgs e)
    {
        if (SampleList.SelectedItem is not WritingSample sample)
        {
            StatusText.Text = "Select a text first.";
            return;
        }

        if (MessageBox.Show(
                this,
                $"Remove \"{sample.Title}\" from your examples? The original file stays where it is.",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _store.RemoveSample(_shownLanguage, sample);
            RefreshSamples();
        }
    }

    private async void Suggest_Click(object sender, RoutedEventArgs e)
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            return;
        }

        _cts = new CancellationTokenSource();
        SuggestButton.Content = "Stop";
        LanguageCombo.IsEnabled = false;
        StatusText.Text = "Comparing your texts with the profile…";
        try
        {
            string proposal = await VoiceProfileService.ProposeAsync(
                AppSettings.Load(),
                ModelPairUi.SelectedSlot(ModelCombo),
                _shownLanguage,
                ProfileBox.Text,
                _store.BuildSamplesPrompt(_shownLanguage),
                _cts.Token);
            ProfileBox.Text = proposal;
            StatusText.Text = "This is a suggestion. Read it, change what is not you, and save it.";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Stopped. The profile is unchanged.";
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SuggestButton.Content = "Suggest a profile";
            LanguageCombo.IsEnabled = true;
            RefreshSamples();
        }
    }

    // ---- My voice ----

    private void RefreshRecording()
    {
        bool recording = _recorder.IsRecording;
        bool ready = VoiceRecording.IsReady;
        RecordButton.IsEnabled = recording || ConsentCheck.IsChecked == true;
        RecordButton.Content = recording ? "Stop" : VoiceRecording.Exists ? "Record again" : "Record";
        PlayButton.IsEnabled = !recording && VoiceRecording.Exists;
        DeleteVoiceButton.IsEnabled = !recording && VoiceRecording.Exists;
        ConsentCheck.IsEnabled = !recording;
        if (!recording)
        {
            RecordingText.Text = ready
                ? "Your voice is recorded. Use Read aloud in the menu to hear a text."
                : ConsentCheck.IsChecked == true
                    ? $"Speak for {VoiceRecording.Shortest.TotalSeconds:0} to {VoiceRecording.Longest.TotalSeconds:0} seconds in a quiet room."
                    : "Confirm first that this is your own voice.";
        }
    }

    private void Consent_Click(object sender, RoutedEventArgs e)
    {
        if (ConsentCheck.IsChecked != true && VoiceRecording.Exists)
        {
            DeleteVoice_Click(sender, e);
            ConsentCheck.IsChecked = VoiceRecording.Exists;
        }

        RefreshRecording();
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder.IsRecording)
        {
            FinishRecording();
            return;
        }

        try
        {
            _player.Close();
            _recorder.Start();
            _recordingStarted = DateTime.UtcNow;
            _timer.Start();
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }

        RefreshRecording();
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
        try
        {
            path = _recorder.Stop();
            VoiceRecording.Keep(path, ConsentCheck.IsChecked == true);
            StatusText.Text = "Recorded. Play it to check that it is clear.";
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }
        finally
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }

        RefreshRecording();
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        _player.Open(new Uri(VoiceRecording.FilePath));
        _player.Play();
    }

    private void DeleteVoice_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(
                this,
                "Delete the recording of your voice from Folio?\n\nThe speech server keeps its own copy in its " +
                "reference_audio folder, in files that start with folio-my-voice. Delete those there as well.",
                "Folio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _player.Close();
            VoiceRecording.Delete();
            ConsentCheck.IsChecked = false;
            StatusText.Text = "The recording is deleted from Folio.";
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }

        RefreshRecording();
    }

    private async void TestServer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ServerText.Text = "Looking…";
            string address = ServerBox.Text.Trim();
            SpeechServerInfo? info = await new SpeechServerClient(address).FindAsync();
            if (info is null)
            {
                ServerText.Text = "No speech server answers at this address.";
                return;
            }

            SaveServerAddress(address);
            ServerText.Text = info.SpeaksDutch
                ? $"Found ({info.Model}). It speaks Dutch and English."
                : $"Found ({info.Model}). This model speaks English only; Dutch needs chatterbox-multilingual.";
        }
        catch (Exception ex)
        {
            ServerText.Text = ex.Message;
        }
    }

    private static void SaveServerAddress(string address)
    {
        var settings = AppSettings.Load();
        if (settings.SpeechServerUrl != address)
        {
            settings.SpeechServerUrl = address;
            settings.Save();
        }
    }

    private void ServerHelp_Click(object sender, RoutedEventArgs e) => HelpWindow.Open(this, "voice");

    // ---- Window ----

    private void ShowProblem(Exception ex)
    {
        CrashLog.Write("VoiceWindow", ex);
        StatusText.Text = ex.Message;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmProfileChange())
        {
            e.Cancel = true;
            return;
        }

        _timer.Stop();
        _cts?.Cancel();
        _recorder.Dispose();
        _player.Close();
    }


}
