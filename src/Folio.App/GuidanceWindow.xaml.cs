using System.Windows;
using System.Windows.Controls;
using Folio.App.Library;

namespace Folio.App;

public partial class GuidanceWindow : Window
{
    private readonly GlobalGuidanceStore _store;
    private readonly FolioSkillStore _skills;
    private FolioSkill? _selectedSkill;
    private bool _loadingSkills;

    public GuidanceWindow()
    {
        InitializeComponent();
        _store = GlobalGuidanceStore.FromSettings();
        _skills = new FolioSkillStore(_store.LibraryRoot);
        Reload();
    }

    private void Reload()
    {
        var snapshot = _store.Load();
        InstructionBox.Text = snapshot.Instruction;
        RulesBox.Text = snapshot.Rules;
        MoralBox.Text = snapshot.Moral;
        PathText.Text = $"Guidance folder: {snapshot.Directory}";
        ReloadSkills(keepId: _selectedSkill?.Id);
        StatusText.Text = "Saved files are loaded into Research and Red-team. MORAL.md always stays on.";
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

        _skills.Save(SkillBox.Text, _selectedSkill.Id);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _store.Save(InstructionBox.Text, RulesBox.Text, MoralBox.Text);
            if (_selectedSkill is not null && !string.IsNullOrWhiteSpace(SkillBox.Text))
            {
                _selectedSkill = _skills.Save(SkillBox.Text, _selectedSkill.Id);
            }

            ReloadSkills(keepId: _selectedSkill?.Id);
            StatusText.Text = "Saved global instruction, rules, moral, and Folio skills.";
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
}
