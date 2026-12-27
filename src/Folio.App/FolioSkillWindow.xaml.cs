using System.Windows;
using Folio.App.Ai;
using Folio.App.Library;

namespace Folio.App;

public partial class FolioSkillWindow : Window
{
    private readonly FolioSkillService _service;
    private readonly string _documentTitle;
    private readonly string _documentMarkdown;
    private readonly IReadOnlyList<string>? _extraTerms;
    private bool _busy;

    public FolioSkillWindow(
        FolioSkillService service,
        string documentTitle,
        string documentMarkdown,
        FolioSkill? skill,
        bool allowGenerate,
        IReadOnlyList<string>? extraTerms = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _documentTitle = documentTitle;
        _documentMarkdown = documentMarkdown;
        _extraTerms = extraTerms;
        ResultSkill = skill;
        SkillBox.Text = skill?.Markdown ?? string.Empty;
        GenerateButton.IsEnabled = allowGenerate;
        StatusText.Text = skill is null
            ? "No stored skill is selected yet. Generate one, or paste a skill and Save."
            : $"Editing {skill.DisplayLabel}.";
    }

    public FolioSkill? ResultSkill { get; private set; }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var settings = AppSettings.Load();
        if (!settings.CanUseAnyModel())
        {
            MessageBox.Show(this, "Make Model A, Model B, or Model C ready in Settings.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _busy = true;
        GenerateButton.IsEnabled = false;
        StatusText.Text = "Model A is writing a Folio skill…";
        try
        {
            ResultSkill = await _service.GenerateAsync(_documentTitle, _documentMarkdown, _extraTerms);
            SkillBox.Text = ResultSkill.Markdown;
            StatusText.Text = $"Generated {ResultSkill.DisplayLabel}. Review it, then Save.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            GenerateButton.IsEnabled = true;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(SkillBox.Text))
            {
                MessageBox.Show(this, "The skill is empty.", "Folio",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ResultSkill = _service.Store.Save(SkillBox.Text, ResultSkill?.Id);
            SkillBox.Text = ResultSkill.Markdown;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
