using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Folio.App.Theme;
using Folio.App.Voice;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>Reads one text aloud, in the person's own recorded voice or in a voice that Windows has.</summary>
public partial class ReadAloudWindow : Window
{
    private const string OwnVoice = "My own voice";

    private readonly string _title;
    private readonly string _markdown;
    private readonly MediaPlayer _player = new();
    private CancellationTokenSource? _cts;
    private string? _audioPath;
    private bool _playing;

    public ReadAloudWindow(string title, string markdown, string? language = null)
    {
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        _title = string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim();
        _markdown = markdown ?? string.Empty;
        TitleText.Text = _title;
        string spoken = string.Join(" ", SpeechText.Paragraphs(_markdown));
        TimeSpan length = SpeechText.EstimateLength(spoken);
        LengthText.Text = spoken.Length == 0
            ? "This text has nothing to read aloud."
            : $"About {Math.Max(1, Math.Round(length.TotalMinutes)):0} minute(s) of speech. Code, tables, and source lists are skipped.";
        LanguageCombo.Items.Add("Nederlands");
        LanguageCombo.Items.Add("English");
        LanguageCombo.SelectedIndex = (language ?? GuessLanguage(spoken)) == "en" ? 1 : 0;
        LanguageCombo.SelectionChanged += (_, _) => RefreshChoice();
        _player.MediaEnded += (_, _) => SetPlaying(false);
        FillVoices();
    }

    private void FillVoices()
    {
        VoiceCombo.Items.Clear();
        if (VoiceRecording.IsReady)
        {
            VoiceCombo.Items.Add(OwnVoice);
        }

        foreach (WindowsVoice voice in WindowsVoices.List())
        {
            VoiceCombo.Items.Add(voice);
        }

        if (VoiceCombo.Items.Count > 0)
        {
            VoiceCombo.SelectedIndex = 0;
        }

        RefreshChoice();
    }

    /// <summary>Counts a few very common words. The person can change the outcome.</summary>
    internal static string GuessLanguage(string text)
    {
        var words = text.ToLowerInvariant().Split([' ', ',', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries).Take(400).ToList();
        int dutch = words.Count(w => w is "de" or "het" or "een" or "en" or "ik" or "niet" or "dat" or "van" or "ook");
        int english = words.Count(w => w is "the" or "and" or "of" or "to" or "is" or "that" or "not" or "with" or "it");
        return english > dutch ? "en" : "nl";
    }

    private bool UsesOwnVoice => VoiceCombo.SelectedItem is OwnVoice;

    private void RefreshChoice()
    {
        OwnVoicePanel.Visibility = UsesOwnVoice ? Visibility.Visible : Visibility.Collapsed;
        bool text = SpeechText.Paragraphs(_markdown).Count > 0;
        StartButton.IsEnabled = _cts is not null ||
                                (text && VoiceCombo.SelectedItem is not null && (!UsesOwnVoice || ReadCheck.IsChecked == true));
        if (VoiceCombo.Items.Count == 0)
        {
            StatusText.Text = "Windows has no voices installed. Record your own, or add one in Windows Settings > Time & language > Speech.";
        }
        else if (!VoiceRecording.IsReady && _audioPath is null && _cts is null)
        {
            StatusText.Text = "These are Windows voices. Choose My voice to record your own in Settings.";
        }
        else if (_audioPath is null && _cts is null)
        {
            StatusText.Text = UsesOwnVoice && VoiceRecording.ExampleFor(SelectedLanguage) is null
                ? "You have no recording in this language yet, so your other language may be heard as an accent."
                : string.Empty;
        }
    }

    private void VoiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshChoice();

    private void ReadCheck_Click(object sender, RoutedEventArgs e) => RefreshChoice();

    private void Voice_Click(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow { Owner = this };
        settings.ShowMyVoice(SelectedLanguage);
        settings.ShowDialog();
        FillVoices();
    }

    private string SelectedLanguage => LanguageCombo.SelectedIndex == 1 ? "en" : "nl";

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            return;
        }

        DropAudio();
        _cts = new CancellationTokenSource();
        StartButton.Content = "Stop";
        VoiceCombo.IsEnabled = false;
        Progress.Value = 0;
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            Progress.Maximum = p.Total;
            Progress.Value = p.Done;
            StatusText.Text = p.Done == p.Total ? "Putting the audio together…" : $"Making part {p.Done + 1} of {p.Total}…";
        });

        string status;
        try
        {
            _audioPath = UsesOwnVoice
                ? await ReadAloudService.ReadWithOwnVoiceAsync(
                    _markdown,
                    SelectedLanguage,
                    new SpeechServerClient(AppSettings.Load().SpeechServerUrl),
                    progress,
                    _cts.Token)
                : await ReadAloudService.ReadWithWindowsVoiceAsync(
                    _markdown,
                    (WindowsVoice)VoiceCombo.SelectedItem,
                    progress,
                    _cts.Token);
            status = "Ready. The audio file is marked as an AI-made voice.";
            Play();
        }
        catch (OperationCanceledException)
        {
            status = "Stopped.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("ReadAloudWindow", ex);
            status = ex.Message;
        }

        _cts.Dispose();
        _cts = null;
        StartButton.Content = "Read aloud";
        VoiceCombo.IsEnabled = true;
        Progress.Visibility = Visibility.Collapsed;
        PlayButton.IsEnabled = SaveButton.IsEnabled = _audioPath is not null;
        RefreshChoice();
        StatusText.Text = status;
    }

    private void Play()
    {
        if (_audioPath is not null)
        {
            _player.Open(new Uri(_audioPath));
            _player.Play();
            SetPlaying(true);
        }
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        PlayButton.Content = playing ? "Stop playing" : "Play";
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_playing)
        {
            _player.Stop();
            SetPlaying(false);
        }
        else
        {
            Play();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_audioPath is null)
        {
            return;
        }

        string name = string.Concat(_title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
        var dialog = new SaveFileDialog
        {
            Title = "Save audio",
            Filter = "WAV audio|*.wav",
            FileName = name + " (AI voice).wav",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            File.Copy(_audioPath, dialog.FileName, overwrite: true);
            StatusText.Text = "Saved. If you publish it, say that the voice is made by AI.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void DropAudio()
    {
        _player.Close();
        SetPlaying(false);
        PlayButton.IsEnabled = SaveButton.IsEnabled = false;
        if (_audioPath is null)
        {
            return;
        }

        try
        {
            File.Delete(_audioPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The player lets go a moment later; Windows clears the temporary folder.
        }

        _audioPath = null;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _cts?.Cancel();
        DropAudio();
    }


}
