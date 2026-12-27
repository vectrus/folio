using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ui;

public class ResearchRedesignTests
{
    [Fact]
    public void WithoutKeys_StartIsDisabled_AndTheReasonIsVisible()
    {
        SettingsIsolation.ResetFolder();
        WpfTestHost.RunSta(() =>
        {
            var window = new ResearchWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { });
            Assert.False(window.StartButtonForTests.IsEnabled);
            Assert.False(string.IsNullOrWhiteSpace(window.StatusTextForTests));
            window.Close();
        });
    }

    [Fact]
    public void Stop_KeepsTheWindowOpen()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new ResearchWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { });
            window.Show();
            window.SetBusyForTests(true);
            window.StopForTests();
            Assert.True(window.IsVisible);
            Assert.True(window.TokenForTests?.IsCancellationRequested);
            window.SetBusyForTests(false);
            window.Close();
        });
    }

    [Fact]
    public void CloseAndEsc_DuringARound_AskFirst()
    {
        SessionRoundUi.ConfirmOverrideForTests = false;
        try
        {
            WpfTestHost.RunSta(() =>
            {
                var window = new ResearchWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { });
                window.Show();
                window.SetBusyForTests(true);
                window.CloseForTests();
                Assert.True(window.IsVisible);
                SessionRoundUi.ConfirmOverrideForTests = true;
                window.CloseForTests();
                Assert.False(window.IsVisible);
            });
        }
        finally
        {
            SessionRoundUi.ConfirmOverrideForTests = null;
        }
    }

    [Fact]
    public void AllSevenModes_StillLoad()
    {
        foreach (ResearchMode mode in Enum.GetValues<ResearchMode>())
        {
            WpfTestHost.RunSta(() =>
            {
                var window = new ResearchWindow("Invented notes", "# Notes\n\nCanal tolls.", _ => { }, mode);
                window.Close();
            });
        }
    }
}
