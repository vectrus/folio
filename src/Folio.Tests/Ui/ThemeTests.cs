using System.Windows;
using System.Windows.Media;
using Folio.App;
using Folio.App.Ai;
using Folio.App.Theme;

namespace Folio.Tests.Ui;

public class ThemeTests
{
    [Fact]
    public void Theme_LoadsWithoutAnApplicationObject()
    {
        WpfTestHost.RunSta(() =>
        {
            var dictionary = new ResourceDictionary
            {
                Source = new Uri("/Folio;component/Theme/FolioFluent.xaml", UriKind.Relative),
            };
            Assert.NotNull(dictionary["AccentBrush"]);
            Assert.NotNull(dictionary["FolioPrimaryButton"]);
            Assert.Equal(Color.FromRgb(0x0F, 0x76, 0x6E), ((SolidColorBrush)dictionary["AccentBrush"]).Color);
        });
    }

    [Fact]
    public void TokenPairs_HaveContrastOfAtLeastFourPointFive()
    {
        AssertContrast("#1A2332", "#F3F4F6");
        AssertContrast("#1A2332", "#FFFFFF");
        AssertContrast("#1A2332", "#FAFAFA");
        AssertContrast("#5C6675", "#F3F4F6");
        AssertContrast("#5C6675", "#FFFFFF");
        AssertContrast("#5C6675", "#FAFAFA");
        AssertContrast("#FFFFFF", "#0F766E");
        AssertContrast("#7A4B00", "#FFF8E7");
        AssertContrast("#0B4F79", "#E8F4FC");
        AssertContrast("#5B3A8C", "#F3ECFA");
        AssertContrast("#1A2332", "#EEF0F3");
    }

    [Fact]
    public void ModelA_HasTheSameColourInTheSharedPalette()
    {
        var research = SpeakerPalette.Background(RedTeamSpeaker.ModelA);
        var blog = SpeakerPalette.Background(RedTeamSpeaker.ModelA);
        var discuss = SpeakerPalette.Background(RedTeamSpeaker.ModelA);
        var redTeam = SpeakerPalette.Background(RedTeamSpeaker.ModelA);
        Assert.Equal(((SolidColorBrush)research).Color, ((SolidColorBrush)blog).Color);
        Assert.Equal(((SolidColorBrush)research).Color, ((SolidColorBrush)discuss).Color);
        Assert.Equal(((SolidColorBrush)research).Color, ((SolidColorBrush)redTeam).Color);
        Assert.Equal(SpeakerPalette.RoleABack, ((SolidColorBrush)research).Color);

        string researchCode = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "ResearchWindow.xaml.cs"));
        string blogCode = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "BlogWindow.xaml.cs"));
        string discussCode = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "DiscussWindow.xaml.cs"));
        string redTeamCode = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "RedTeamWindow.xaml.cs"));
        Assert.Contains("SpeakerPalette.Background", researchCode, StringComparison.Ordinal);
        Assert.Contains("SpeakerPalette.Background", blogCode, StringComparison.Ordinal);
        Assert.Contains("SpeakerPalette.Background", discussCode, StringComparison.Ordinal);
        Assert.Contains("SpeakerPalette.Background", redTeamCode, StringComparison.Ordinal);
    }

    [Fact]
    public void FolioTheme_Apply_WorksOnAWindow()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new Window { Width = 320, Height = 200, Content = new System.Windows.Controls.TextBlock { Text = "Theme" } };
            FolioTheme.Apply(window);
            Assert.NotNull(window.Background);
            window.Close();
        });
    }

    private static void AssertContrast(string foreground, string background)
    {
        double ratio = Contrast(Parse(foreground), Parse(background));
        Assert.True(ratio >= 4.5, $"{foreground} on {background} is {ratio:0.00}");
    }

    private static Color Parse(string hex)
    {
        hex = hex.TrimStart('#');
        return Color.FromRgb(
            Convert.ToByte(hex[..2], 16),
            Convert.ToByte(hex[2..4], 16),
            Convert.ToByte(hex[4..6], 16));
    }

    private static double Contrast(Color a, Color b)
    {
        double l1 = Luminance(a);
        double l2 = Luminance(b);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
}
