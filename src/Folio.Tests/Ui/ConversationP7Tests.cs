using System.Windows;
using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ui;

public class ConversationP7Tests
{
    [Fact]
    public void Discuss_KeepsSendDefault_AndAskButtons()
    {
        SettingsIsolation.ResetFolder();
        WpfTestHost.RunSta(() =>
        {
            var window = NewDiscuss();
            window.Show();
            window.Width = 1100;
            window.UpdateLayout();
            Assert.True(window.SendButton.IsDefault);
            Assert.Equal(Visibility.Visible, window.AskAButton.Visibility);
            Assert.Equal(Visibility.Visible, window.AskBButton.Visibility);
            Assert.Equal(Visibility.Visible, window.AskBothButton.Visibility);
            window.Close();
        });
    }

    [Fact]
    public void Discuss_ModelC_TogglesAskC()
    {
        SettingsIsolation.ResetFolder();
        var settings = AppSettings.Load();
        settings.ModelCEnabled = false;
        settings.Save();
        WpfTestHost.RunSta(() =>
        {
            var off = NewDiscuss();
            off.Show();
            Assert.Equal(Visibility.Collapsed, off.AskCButton.Visibility);
            off.Close();
        });

        settings = AppSettings.Load();
        settings.ModelCEnabled = true;
        settings.Save();
        WpfTestHost.RunSta(() =>
        {
            var on = NewDiscuss();
            on.Show();
            on.Width = 1100;
            on.UpdateLayout();
            Assert.Equal(Visibility.Visible, on.AskCButton.Visibility);
            on.Close();
        });
        SettingsIsolation.ResetFolder();
    }

    [Fact]
    public void RedTeam_And_Discuss_OpenWithoutStarting()
    {
        WpfTestHost.RunSta(() =>
        {
            var red = new RedTeamWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { });
            Assert.Equal("Red-team / Devil's advocate", red.Title);
            red.Close();
            var discuss = NewDiscuss();
            discuss.Close();
        });
    }

    [Fact]
    public void AnalyzePanel_StillOffersDiscussThisTheme()
    {
        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MemoryAnalyzePanel.xaml"));
        Assert.Contains("Discuss this theme", xaml, StringComparison.Ordinal);
        string code = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "MemoryAnalyzePanel.xaml.cs"));
        Assert.Contains("new DiscussWindow", code, StringComparison.Ordinal);
    }

    private static DiscussWindow NewDiscuss() =>
        new(
            () => new DiscussHostState(
                new DiscussTabSnapshot("tab1", "Invented notes", "# Notes\n\nCanal tolls.", "Canal tolls."),
                [new DiscussTabSnapshot("tab1", "Invented notes", "# Notes\n\nCanal tolls.", "Canal tolls.")]),
            _ => { },
            (_, _) => { },
            _ => { });
}
