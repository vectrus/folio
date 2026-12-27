using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Folio.App;

namespace Folio.Tests.Ui;

/// <summary>
/// Renders a window off-screen and saves a PNG. WebView2 content does not appear.
/// </summary>
internal static class WindowScreenshot
{
    internal static string Capture(Window window, string path, double scale = 1.0, Action<Window>? prepare = null)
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

        if (window.SizeToContent == SizeToContent.Manual && (window.Height <= 0 || double.IsNaN(window.Height)))
        {
            window.Height = window.MinHeight > 0 ? window.MinHeight : 640;
        }

        window.Show();
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        WaitForAsyncContent(window);
        if (prepare is not null)
        {
            prepare(window);
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }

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

    private static void WaitForAsyncContent(Window window)
    {
        if (window is MemoryWindow memory)
        {
            PumpUntil(window, () => memory.NodeCountForTests > 0);
            return;
        }

        if (window is MemoryAnalyzeWindow)
        {
            PumpUntil(window, () =>
            {
                var status = FindStatus(window);
                return status is not null &&
                       !string.IsNullOrWhiteSpace(status.Text) &&
                       !status.Text.Contains("Reading memory", StringComparison.Ordinal);
            });
        }
    }

    internal static void Pump(Window window, TimeSpan time)
    {
        var start = DateTime.UtcNow;
        PumpUntil(window, () => DateTime.UtcNow - start > time);
    }

    private static void PumpUntil(Window window, Func<bool> ready)
    {
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(8))
        {
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            if (ready())
            {
                return;
            }

            Thread.Sleep(40);
        }
    }

    private static System.Windows.Controls.TextBlock? FindStatus(DependencyObject root)
    {
        if (root is System.Windows.Controls.TextBlock { Name: "StatusText" } named)
        {
            return named;
        }

        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindStatus(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
