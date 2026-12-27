using System.Windows;
using System.Windows.Media;

namespace Folio.App.Theme;

internal static class FolioTheme
{
    internal static void Apply(FrameworkElement element)
    {
        string source = SystemParameters.HighContrast
            ? "pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.HC.xaml"
            : "/Folio;component/Theme/FolioFluent.xaml";

        var dictionary = new ResourceDictionary { Source = new Uri(source, UriKind.RelativeOrAbsolute) };
        if (SystemParameters.HighContrast)
        {
            dictionary["CanvasBrush"] = SystemColors.WindowBrush;
            dictionary["SurfaceBrush"] = SystemColors.WindowBrush;
            dictionary["SubtleBrush"] = SystemColors.ControlBrush;
            dictionary["InkBrush"] = SystemColors.WindowTextBrush;
            dictionary["MutedBrush"] = SystemColors.GrayTextBrush;
            dictionary["AccentBrush"] = SystemColors.HighlightBrush;
            dictionary["AccentHoverBrush"] = SystemColors.HighlightBrush;
            dictionary["AccentSoftBrush"] = SystemColors.WindowBrush;
            dictionary["LineBrush"] = SystemColors.WindowTextBrush;
            dictionary["LineStrongBrush"] = SystemColors.WindowTextBrush;
        }

        element.Resources.MergedDictionaries.Add(dictionary);
        if (element is Window window)
        {
            window.Background = SystemParameters.HighContrast
                ? SystemColors.WindowBrush
                : (Brush)dictionary["CanvasBrush"] ?? new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
            window.Foreground = SystemParameters.HighContrast
                ? SystemColors.WindowTextBrush
                : (Brush)dictionary["InkBrush"] ?? new SolidColorBrush(Color.FromRgb(0x1A, 0x23, 0x32));
            window.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            window.FontSize = 14;
        }
    }
}
