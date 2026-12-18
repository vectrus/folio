using System.Windows;
using Folio.App.Library;

namespace Folio.App;

public partial class GuidanceWindow : Window
{
    private readonly GlobalGuidanceStore _store;

    public GuidanceWindow()
    {
        InitializeComponent();
        _store = GlobalGuidanceStore.FromSettings();
        Reload();
    }

    private void Reload()
    {
        var snapshot = _store.Load();
        InstructionBox.Text = snapshot.Instruction;
        RulesBox.Text = snapshot.Rules;
        MoralBox.Text = snapshot.Moral;
        PathText.Text = $"Guidance folder: {snapshot.Directory}";
        StatusText.Text = "Saved files are loaded into Research and Red-team by default.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _store.Save(InstructionBox.Text, RulesBox.Text, MoralBox.Text);
            StatusText.Text = "Saved global instruction, rules, and moral.";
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
            "Replace FOLIO.md, RULES.md, and MORAL.md with the shipped defaults? Your current edits in those three files will be overwritten.",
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
