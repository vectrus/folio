using System.Windows;
using Folio.App;

namespace Folio.Tests.Ui;

public class LibraryP8Tests
{
    [Fact]
    public void DeleteProject_WarnsThatDeletionIsPermanent_AndDefaultsToNo()
    {
        string source = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "LibraryWindow.xaml.cs"));
        Assert.Contains("Permanently delete project", source, StringComparison.Ordinal);
        Assert.Contains("MessageBoxResult.No", source, StringComparison.Ordinal);
        Assert.Contains("itemCount", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Guidance_AsksBeforeClosingWithUnsavedText()
    {
        string source = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "GuidanceWindow.xaml.cs"));
        Assert.Contains("Save changes to guidance before closing?", source, StringComparison.Ordinal);
        Assert.Contains("MessageBoxButton.YesNoCancel", source, StringComparison.Ordinal);
        Assert.Contains("because another skill was chosen", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_UsesThePlannedSize_AndKeepsEverySection()
    {
        WpfTestHost.RunSta(() =>
        {
            var window = new SettingsWindow();
            Assert.Equal(960, window.Width);
            Assert.Equal(700, window.Height);
            Assert.Equal(720, window.MinWidth);
            Assert.Equal(520, window.MinHeight);
            Assert.Equal(Visibility.Visible, window.SaveButton.Visibility);
            window.Close();
        });

        string xaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "SettingsWindow.xaml"));
        foreach (string section in new[] { "Connections", "Models", "Answers", "Limits", "Library and search" })
        {
            Assert.Contains(section, xaml, StringComparison.Ordinal);
        }
    }
}
