using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Folio.App.Ai;
using Folio.App.Ingest;
using Folio.App.Theme;
using Folio.App.Voice;
using Microsoft.Win32;

namespace Folio.App;

/// <summary>Where the person sets how blog drafts sound: a profile per language, and their own texts as examples.</summary>
public partial class VoiceWindow : Window
{
    private readonly VoiceProfileStore _store = VoiceProfileStore.FromSettings();
    private CancellationTokenSource? _cts;
    private string _savedProfile = string.Empty;
    private string _shownLanguage = "nl";
    private bool _ready;

    public VoiceWindow(string language = "nl")
    {
        InitializeComponent();
        FolioDialogTheme.Apply(this);
        var settings = AppSettings.Load();
        ModelPairUi.FillSlotCombo(ModelCombo, settings, settings.BlogPair().Primary);
        LanguageCombo.Items.Add("Nederlands");
        LanguageCombo.Items.Add("English");
        _shownLanguage = BlogVoice.IsDutch(language) ? "nl" : "en";
        LanguageCombo.SelectedIndex = _shownLanguage == "nl" ? 0 : 1;
        _ready = true;
        ShowLanguage();
        ModelCombo.SelectionChanged += (_, _) => RefreshDestination();
        RefreshDestination();
    }

    // ---- Writing style ----

    private void ShowLanguage()
    {
        ProfileBox.Text = _store.LoadProfile(_shownLanguage);
        _savedProfile = ProfileBox.Text;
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

        _cts?.Cancel();
    }


}
