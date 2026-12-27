using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Folio.App.Theme;

namespace Folio.App.Help;

/// <summary>Help pages and the setup check. Stays open beside the window it was opened from.</summary>
public partial class HelpWindow : Window
{
    private IReadOnlyList<SetupGroup> _groups = Array.Empty<SetupGroup>();
    private string _shownId = string.Empty;
    private bool _checking;
    private bool _closed;

    public HelpWindow(string? topicId = null)
    {
        InitializeComponent();
        FolioTheme.Apply(this);
        TopicList.ItemsSource = HelpContent.Topics;
        Closed += (_, _) => _closed = true;
        ShowTopic(topicId ?? HelpContent.FirstId);
    }

    /// <summary>Tests show a fixed result instead of looking at the machine.</summary>
    internal static bool SuppressSetupCheckForTests { get; set; }

    internal string ShownTopicId => _shownId;

    /// <summary>
    /// Opens help for a window, or reuses the one that is already open there. The help window belongs to that
    /// window, so it also works while a dialog blocks the main window.
    /// </summary>
    public static void Open(Window owner, string? topicId = null)
    {
        HelpWindow? help = owner as HelpWindow ?? owner.OwnedWindows.OfType<HelpWindow>().FirstOrDefault();
        if (help is null)
        {
            help = new HelpWindow(topicId) { Owner = owner };
            help.Show();
            return;
        }

        if (topicId is not null)
        {
            help.ShowTopic(topicId);
        }

        help.Activate();
    }

    /// <summary>F1 in any Folio window opens the page that belongs to it.</summary>
    public static void RegisterF1() =>
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler((sender, e) =>
        {
            if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None && sender is Window window and not HelpWindow)
            {
                e.Handled = true;
                Open(window, HelpContent.TopicFor(window.GetType().Name));
            }
        }));

    public void ShowTopic(string id)
    {
        HelpTopic topic = HelpContent.Get(id);
        if (!TopicList.Items.Contains(topic))
        {
            SearchBox.Clear();
        }

        TopicList.SelectedItem = topic;
        TopicList.ScrollIntoView(topic);
        Show(topic);
    }

    private void Show(HelpTopic topic)
    {
        if (_shownId == topic.Id)
        {
            return;
        }

        _shownId = topic.Id;
        bool setup = topic.Id == HelpContent.SetupId;
        SetupView.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        PageView.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        if (!setup)
        {
            PageView.Document = HelpDocument.Build(topic.Markdown, OpenHelpLink);
        }
        else if (_groups.Count == 0 && !SuppressSetupCheckForTests)
        {
            _ = CheckAsync();
        }
    }

    private void OpenHelpLink(string address)
    {
        if (address.StartsWith("help:", StringComparison.Ordinal))
        {
            ShowTopic(address["help:".Length..]);
        }
        else
        {
            Try(() => SetupActions.OpenLink(address));
        }
    }

    private void TopicList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TopicList.SelectedItem is HelpTopic topic)
        {
            Show(topic);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        List<HelpTopic> found = HelpContent.Topics.Where(t => t.Matches(SearchBox.Text)).ToList();
        TopicList.ItemsSource = found;
        NoResultsText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TopicList.SelectedItem = found.FirstOrDefault(t => t.Id == _shownId);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Clear();
            }
            else
            {
                Close();
            }
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (e.Key == Key.Enter && SearchBox.IsKeyboardFocused && TopicList.Items.Count > 0)
        {
            e.Handled = true;
            TopicList.SelectedIndex = 0;
        }
    }

    // ---- Setup check ----

    private async Task CheckAsync()
    {
        if (_checking)
        {
            return;
        }

        _checking = true;
        RecheckButton.IsEnabled = false;
        SetupStatus.Text = "Checking your computer…";
        try
        {
            IReadOnlyList<SetupGroup> groups = await SetupCheck.RunAsync(AppSettings.Load());
            if (!_closed)
            {
                ShowSetup(groups);
            }
        }
        catch (Exception ex)
        {
            SetupStatus.Text = "The check did not finish: " + ex.Message;
        }
        finally
        {
            _checking = false;
            RecheckButton.IsEnabled = true;
        }
    }

    internal void ShowSetup(IReadOnlyList<SetupGroup> groups)
    {
        _groups = groups;
        SetupGroups.ItemsSource = groups;
        CopyReportButton.IsEnabled = true;
        SetupStatus.Text = $"Checked at {DateTime.Now:HH:mm}.";
    }

    private async void Recheck_Click(object sender, RoutedEventArgs e) => await CheckAsync();

    private void CopyReport_Click(object sender, RoutedEventArgs e) =>
        Copy(SetupCheck.ToReport(_groups), "Overview copied.");

    private void CopyCommand_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { Command: { } command } item)
        {
            Copy(command, $"Command for {item.Name} copied. Paste it in PowerShell.");
        }
    }

    private void OpenDownload_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { DownloadUrl: { } url })
        {
            Try(() => SetupActions.OpenLink(url));
        }
    }

    private void RunCommand_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { Command: { } command } item)
        {
            return;
        }

        MessageBoxResult answer = MessageBox.Show(
            this,
            $"Folio will open a PowerShell window and run this for {item.Name}:\n\n{command}\n\n" +
            "Continue? When it is finished, choose Check again.",
            "Folio",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK)
        {
            Try(() => SetupActions.RunInPowerShell(command));
            SetupStatus.Text = "Choose Check again when the PowerShell window says it is finished.";
        }
    }

    private void ReadMore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SetupGroup group)
        {
            ShowTopic(group.HelpTopic);
        }
    }

    private static SetupItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as SetupItem;

    private void Copy(string text, string done)
    {
        try
        {
            Clipboard.SetText(text);
            SetupStatus.Text = done;
        }
        catch
        {
            // Another program can hold the clipboard for a moment.
            SetupStatus.Text = "The clipboard is in use. Try again.";
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
