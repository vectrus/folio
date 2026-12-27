using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Folio.Tests.Ui;

/// <summary>
/// Renders a window off-screen and saves a PNG. WebView2 content does not appear.
/// </summary>
internal static class WindowScreenshot
{
    internal static string Capture(Window window, string path, double scale = 1.0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.Left = -20000;
        window.Top = -20000;
        if (window.Width <= 0 || double.IsNaN(window.Width))
        {
            window.Width = window.MinWidth > 0 ? window.MinWidth : 960;
        }

        if (window.Height <= 0 || double.IsNaN(window.Height))
        {
            window.Height = window.MinHeight > 0 ? window.MinHeight : 640;
        }

        window.Show();
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);

        FrameworkElement target = window;
        if (Math.Abs(scale - 1.0) > 0.01)
        {
            window.LayoutTransform = new ScaleTransform(scale, scale);
            window.UpdateLayout();
        }

        int width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * scale));
        int height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * scale));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(target);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        window.Close();
        return path;
    }
}
