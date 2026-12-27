using Folio.App;

namespace Folio.Tests.Ui;

public class BlogRedesignTests
{
    [Fact]
    public void SavedNoteBrief_IsVisibleWithoutUnfolding()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new BlogWindow("Workbench lamp", "The lamp goes on.", _ => { }, "Workbench lamp\n\nThe lamp goes on.");
            Assert.Contains("The lamp goes on.", window.BriefForTests, StringComparison.Ordinal);
            window.Close();
        });
    }

    [Fact]
    public void Stop_KeepsTheBlogWindowOpen()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new BlogWindow("Invented notes", "# Notes\n\nThe lamp goes on.", _ => { });
            window.Show();
            window.SetBusyForTests(true);
            window.StopForTests();
            Assert.True(window.IsVisible);
            Assert.True(window.TokenForTests?.IsCancellationRequested);
            window.SetBusyForTests(false);
            window.Close();
        });
    }
}
