using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Folio.App.Library;
using Folio.App.Theme;

namespace Folio.App;

public partial class GuidanceWindow : Window
{
    private readonly GlobalGuidanceStore _store;
    private readonly FolioSkillStore _skills;
    private FolioSkill? _selectedSkill;
    private bool _loadingSkills;
    private bool _syncingSections;
    private bool _forceClose;
    private string _savedInstruction = string.Empty;
    private string _savedRules = string.Empty;
    private string _savedMoral = string.Empty;

    public GuidanceWindow()
    {
        InitializeComponent();
        if (Application.Current is not null)
        {
            FolioTheme.Apply(this);
        }

        _store = GlobalGuidanceStore.FromSettings();
        _skills = new FolioSkillStore(_store.LibraryRoot);
        SectionList.SelectedIndex = 0;
        Reload();
    }

    private void Reload()
    {
        var snapshot = _store.Load();
        InstructionBox.Text = snapshot.Instruction;
        RulesBox.Text = snapshot.Rules;
        MoralBox.Text = snapshot.Moral;
        _savedInstruction = snapshot.Instruction;
        _savedRules = snapshot.Rules;
        _savedMoral = snapshot.Moral;
        PathText.Text = $"Guidance folder: {snapshot.Directory}";
        ReloadSkills(keepId: _selectedSkill?.Id);
        StatusText.Text = _store.MoralDiffersFromDefault()
            ? "MORAL.md holds your own text. Folio ships a newer one; Restore defaults puts it in place."
            : "Saved files are loaded into every AI session. MORAL.md always stays on.";
        UpdateEditorTitle();
    }

    private void ReloadSkills(string? keepId)
    {
        _loadingSkills = true;
        var list = _skills.List();
        SkillList.ItemsSource = list;
        FolioSkill? selected = null;
        if (!string.IsNullOrWhiteSpace(keepId))
        {
            selected = list.FirstOrDefault(s => string.Equals(s.Id, keepId, StringComparison.OrdinalIgnoreCase));
        }

        selected ??= list.FirstOrDefault();
        SkillList.SelectedItem = selected;
        _selectedSkill = selected;
        SkillBox.Text = selected?.Markdown ?? string.Empty;
        RestoreSkillButton.IsEnabled = selected is not null
            && FolioSkillDefaults.TryGetSeed(selected.Id) is not null;
        _loadingSkills = false;
    }

    private void SkillList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSkills)
        {
            return;
        }

        PersistVisibleSkillEdit();
        _selectedSkill = SkillList.SelectedItem as FolioSkill;
        SkillBox.Text = _selectedSkill?.Markdown ?? string.Empty;
        RestoreSkillButton.IsEnabled = _selectedSkill is not null
            && FolioSkillDefaults.TryGetSeed(_selectedSkill.Id) is not null;
    }

    private void PersistVisibleSkillEdit()
    {
        if (_selectedSkill is null || string.IsNullOrWhiteSpace(SkillBox.Text))
        {
            return;
        }

        if (string.Equals(SkillBox.Text.Trim(), _selectedSkill.Markdown.Trim(), StringComparison.Ordinal))
        {
            return;
        }

        if (FolioSkillGuard.FindProblem(SkillBox.Text) is { } problem)
        {
            MessageBox.Show(
                this,
                "Your change to \"" + _selectedSkill.Title + "\" was not saved.\n\n" + problem,
                "Folio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _skills.Save(SkillBox.Text, _selectedSkill.Id);
        StatusText.Text = $"Saved skill \"{_selectedSkill.Title}\" because another skill was chosen.";
    }

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSections || SectionList.SelectedItem is not ListBoxItem item || item.Tag is null)
        {
            return;
        }

        if (int.TryParse(item.Tag.ToString(), out int index))
        {
            _syncingSections = true;
            Tabs.SelectedIndex = index;
            _syncingSections = false;
            UpdateEditorTitle();
        }
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSections || !ReferenceEquals(e.Source, Tabs))
        {
            return;
        }

        _syncingSections = true;
        SectionList.SelectedIndex = Tabs.SelectedIndex;
        _syncingSections = false;
        UpdateEditorTitle();
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingSkills)
        {
            return;
        }

        UpdateEditorTitle();
    }

    private void UpdateEditorTitle()
    {
        SkillList.Visibility = Tabs.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
        string title = Tabs.SelectedIndex switch
        {
            1 => "Rules",
            2 => "Moral",
            3 => _selectedSkill?.Title ?? "Skills per subject",
            _ => "Instruction",
        };
        if (IsDirty())
        {
            title += " · edited";
        }

        EditorTitleText.Text = title;
        RestoreSkillButton.Visibility = Tabs.SelectedIndex == 3 &&
            _selectedSkill is not null &&
            FolioSkillDefaults.TryGetSeed(_selectedSkill.Id) is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private bool IsDirty()
    {
        if (!string.Equals(InstructionBox.Text, _savedInstruction, StringComparison.Ordinal) ||
            !string.Equals(RulesBox.Text, _savedRules, StringComparison.Ordinal) ||
            !string.Equals(MoralBox.Text, _savedMoral, StringComparison.Ordinal))
        {
            return true;
        }

        return _selectedSkill is not null &&
               !string.Equals(SkillBox.Text.Trim(), _selectedSkill.Markdown.Trim(), StringComparison.Ordinal);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_forceClose || !IsDirty())
        {
            return;
        }

        var ask = MessageBox.Show(
            this,
            "Save changes to guidance before closing?",
            "Folio",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        if (ask == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
            return;
        }

        if (ask == MessageBoxResult.Yes)
        {
            Save_Click(this, new RoutedEventArgs());
            if (IsDirty())
            {
                e.Cancel = true;
            }
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _store.Save(InstructionBox.Text, RulesBox.Text, MoralBox.Text);
            _savedInstruction = InstructionBox.Text;
            _savedRules = RulesBox.Text;
            _savedMoral = MoralBox.Text;
            if (FolioSkillGuard.FindProblem(SkillBox.Text) is { } problem)
            {
                StatusText.Text = "Instruction, rules, and moral are saved. The skill is not: " + problem;
                UpdateEditorTitle();
                return;
            }

            if (_selectedSkill is not null && !string.IsNullOrWhiteSpace(SkillBox.Text))
            {
                _selectedSkill = _skills.Save(SkillBox.Text, _selectedSkill.Id);
            }

            ReloadSkills(keepId: _selectedSkill?.Id);
            StatusText.Text = "Saved global instruction, rules, moral, and Folio skills.";
            UpdateEditorTitle();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var ask = MessageBox.Show(
            this,
            "Replace FOLIO.md, RULES.md, and MORAL.md with the shipped defaults? Your current edits in those three files will be overwritten. Folio skills are not changed.",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _store.RestoreDefaults();
            Reload();
            StatusText.Text = "Restored default instruction, rules, and moral.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RestoreSkill_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSkill is null || FolioSkillDefaults.TryGetSeed(_selectedSkill.Id) is null)
        {
            MessageBox.Show(this, "Select a shipped seed skill to restore.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var ask = MessageBox.Show(
            this,
            $"Replace skill \"{_selectedSkill.Title}\" with the shipped seed? Your edits to this skill will be overwritten.",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _skills.RestoreSeed(_selectedSkill.Id);
            ReloadSkills(keepId: _selectedSkill.Id);
            StatusText.Text = $"Restored seed skill {_selectedSkill.Id}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    internal void ForceCloseForTests()
    {
        _forceClose = true;
        Close();
    }
}
