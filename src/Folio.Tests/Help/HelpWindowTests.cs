using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using Folio.App;
using Folio.App.Help;
using Folio.Tests.Ui;

namespace Folio.Tests.Help;

public class HelpWindowTests
{
    [Fact]
    public void EveryTopic_HasATitleAndText_AndItsLinksWork()
    {
        var ids = HelpContent.Topics.Select(t => t.Id).ToHashSet();
        foreach (HelpTopic topic in HelpContent.Topics.Where(t => t.Id != HelpContent.SetupId))
        {
            Assert.StartsWith("# ", topic.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("{version}", topic.Markdown, StringComparison.Ordinal);
            foreach (Match link in Regex.Matches(topic.Markdown, @"\]\(([^)]+)\)"))
            {
                string target = link.Groups[1].Value;
                Assert.True(
                    target.StartsWith("https://", StringComparison.Ordinal) ||
                    (target.StartsWith("help:", StringComparison.Ordinal) && ids.Contains(target[5..])),
                    $"{topic.Id}: {target}");
            }
        }
    }

    [Fact]
    public void EveryMenuTag_AndWindowTopic_IsARealPage()
    {
        var ids = HelpContent.Topics.Select(t => t.Id).ToHashSet();
        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MainWindow.xaml"));
        MatchCollection tags = Regex.Matches(xaml, "HelpMenuItem_Click\" Tag=\"([^\"]+)\"");
        Assert.NotEmpty(tags);
        Assert.All(tags, m => Assert.Contains(m.Groups[1].Value, ids));
        foreach (Type window in typeof(MainWindow).Assembly.GetTypes().Where(t => typeof(Window).IsAssignableFrom(t)))
        {
            Assert.Contains(HelpContent.TopicFor(window.Name), ids);
        }
    }

    [Theory]
    [InlineData("tesseract", "ocr")]
    [InlineData("TESSERACT", HelpContent.SetupId)]
    [InlineData("ollama pull", "ollama")]
    [InlineData("ctrl+shift+n", "shortcuts")]
    public void Search_FindsThePage(string words, string id)
    {
        Assert.Contains(HelpContent.Topics.Where(t => t.Matches(words)), t => t.Id == id);
    }

    [Fact]
    public void F1_OpensOneHelpWindow_OwnedByTheWindowItWasPressedIn()
    {
        WpfTestHost.RunSta(() =>
        {
            HelpWindow.SuppressSetupCheckForTests = true;
            HelpWindow.RegisterF1();
            var window = new Window { Left = -20000, Top = -20000, Width = 300, Height = 200, ShowInTaskbar = false };
            window.Show();
            for (int i = 0; i < 2; i++)
            {
                window.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window)!,
                    0,
                    System.Windows.Input.Key.F1)
                {
                    RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
                });
            }

            Assert.IsType<HelpWindow>(Assert.Single(window.OwnedWindows.Cast<Window>()));
            window.Close();
        });
    }

    /// <summary>Only with FOLIO_SHOT_MILESTONE set, like MilestoneScreenshotTests. Checks the real computer.</summary>
    [Fact]
    public async Task CaptureHelp()
    {
        string? milestone = Environment.GetEnvironmentVariable("FOLIO_SHOT_MILESTONE");
        if (string.IsNullOrWhiteSpace(milestone))
        {
            return;
        }

        string shots = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolioNight", "shots", milestone);
        IReadOnlyList<SetupGroup> real = await SetupCheck.RunAsync(new AppSettings());
        IReadOnlyList<SetupGroup> empty = SetupCheck.Run(new AppSettings(), new SetupCheckTests.FakeProbe());
        WpfTestHost.RunSta(() =>
        {
            HelpWindow.SuppressSetupCheckForTests = true;
            foreach (string id in new[] { "getting-started", "ocr", "ollama" })
            {
                WindowScreenshot.Capture(new HelpWindow(id), Path.Combine(shots, $"help-{id}.png"));
            }

            WindowScreenshot.Capture(new HelpWindow(HelpContent.SetupId) { Height = 1500 }, Path.Combine(shots, "help-setup-real.png"), 1.0,
                w => ((HelpWindow)w).ShowSetup(real));
            WindowScreenshot.Capture(new HelpWindow(HelpContent.SetupId) { Height = 1500 }, Path.Combine(shots, "help-setup-empty.png"), 1.0,
                w => ((HelpWindow)w).ShowSetup(empty));
            var main = new MainWindow();
            main.ShowEmptyState();
            WindowScreenshot.Capture(main, Path.Combine(shots, "help-main.png"));
        });
        File.WriteAllText(Path.Combine(shots, "setup-report.txt"), SetupCheck.ToReport(real));
    }

    [Fact]
    public void Window_ShowsEveryPage_SearchesAndShowsTheSetupCheck()
    {
        WpfTestHost.RunSta(() =>
        {
            HelpWindow.SuppressSetupCheckForTests = true;
            var window = new HelpWindow();
            Assert.Equal(HelpContent.FirstId, window.ShownTopicId);

            foreach (HelpTopic topic in HelpContent.Topics)
            {
                window.ShowTopic(topic.Id);
                Assert.Equal(topic.Id, window.ShownTopicId);
                if (topic.Id != HelpContent.SetupId)
                {
                    FlowDocument document = window.PageView.Document;
                    string text = new TextRange(document.ContentStart, document.ContentEnd).Text;
                    Assert.DoesNotContain("**", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("|", text, StringComparison.Ordinal);
                }
            }

            window.SearchBox.Text = "zzzz";
            Assert.Equal(Visibility.Visible, window.NoResultsText.Visibility);
            window.ShowTopic("ocr");
            Assert.Equal(string.Empty, window.SearchBox.Text);
            Assert.Equal("ocr", window.ShownTopicId);

            window.ShowTopic(HelpContent.SetupId);
            window.ShowSetup(SetupCheck.Run(new AppSettings(), new SetupCheckTests.FakeProbe()));
            Assert.Equal(3, window.SetupGroups.Items.Count);
            window.Close();
        });
    }
}
