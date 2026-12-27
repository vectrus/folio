using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;
using Folio.App;
using Folio.App.Theme;

namespace Folio.Tests.Ui;

public class ThemePolishTests
{
    [Fact]
    public void ComboBox_OpensFromItsWholeWidth_AndKeepsTypedText()
    {
        WpfTestHost.RunSta(() =>
        {
            var plain = new ComboBox { Width = 200, ItemsSource = new[] { "one", "two" }, SelectedIndex = 0 };
            var editable = new ComboBox { Width = 200, IsEditable = true, ItemsSource = new[] { "one", "two" } };
            var window = new Window
            {
                Content = new StackPanel { Children = { plain, editable } },
                Width = 400,
                Height = 300,
                Left = -20000,
                Top = -20000,
                WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false,
            };
            FolioTheme.Apply(window);
            window.Show();
            window.UpdateLayout();
            try
            {
                var toggle = Assert.IsType<ToggleButton>(plain.Template.FindName("Toggle", plain));
                Assert.True(toggle.ActualWidth >= 195, $"The clickable part is {toggle.ActualWidth:0} wide.");
                Assert.True(toggle.ActualHeight >= 28, $"The clickable part is {toggle.ActualHeight:0} high.");

                toggle.IsChecked = true;
                Assert.True(plain.IsDropDownOpen);
                plain.IsDropDownOpen = false;
                Assert.False(toggle.IsChecked);

                var box = Assert.IsType<TextBox>(editable.Template.FindName("PART_EditableTextBox", editable));
                Assert.Equal(Visibility.Visible, box.Visibility);
                box.Text = "my-own-model";
                Assert.Equal("my-own-model", editable.Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void MapAssets_StayOnDiskInASingleFileBuild()
    {
        var project = XDocument.Load(Path.Combine(UiInventory.FindAppDirectory(), "Folio.App.csproj"));
        var assets = project.Descendants("None").Single(e => (string?)e.Attribute("Update") == @"Assets\**");
        Assert.Equal("true", (string?)assets.Element("ExcludeFromSingleFile"));
        Assert.Equal("PreserveNewest", (string?)assets.Element("CopyToPublishDirectory"));
    }

    [Fact]
    public void EnumWords_ReadsAsText()
    {
        var converter = new EnumWordsConverter();
        Assert.Equal("Model default", converter.Convert(Folio.App.Ai.EffortLevel.ModelDefault, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }
}
