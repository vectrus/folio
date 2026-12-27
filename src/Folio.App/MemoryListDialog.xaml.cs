using System.Windows;
using System.Windows.Input;

namespace Folio.App;

public partial class MemoryListDialog : Window
{
    public MemoryListDialog(
        string title,
        string hint,
        IEnumerable<MemoryListChoice> items,
        string acceptLabel,
        string? extraLabel = null)
    {
        InitializeComponent();
        Folio.App.Theme.FolioDialogTheme.Apply(this);
        Title = title;
        HintText.Text = hint;
        AcceptButton.Content = acceptLabel;
        if (!string.IsNullOrWhiteSpace(extraLabel))
        {
            ExtraButton.Content = extraLabel;
            ExtraButton.Visibility = Visibility.Visible;
            if (extraLabel.Contains("trash", StringComparison.OrdinalIgnoreCase))
            {
                ExtraButton.Foreground = System.Windows.Media.Brushes.Firebrick;
            }
        }

        var list = items.ToList();
        ItemList.ItemsSource = list;
        if (list.Count > 0)
        {
            ItemList.SelectedIndex = 0;
        }
    }

    public MemoryListChoice? SelectedChoice { get; private set; }

    public bool ExtraChosen { get; private set; }

    private void ItemList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => TryAccept();

    private void Accept_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void Extra_Click(object sender, RoutedEventArgs e)
    {
        ExtraChosen = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void TryAccept()
    {
        if (ItemList.SelectedItem is not MemoryListChoice choice)
        {
            MessageBox.Show(this, "Select an item first.", "Folio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedChoice = choice;
        DialogResult = true;
        Close();
    }
}

public sealed class MemoryListChoice
{
    public MemoryListChoice(string label, object payload)
    {
        Label = label;
        Payload = payload;
    }

    public string Label { get; }

    public object Payload { get; }
}
