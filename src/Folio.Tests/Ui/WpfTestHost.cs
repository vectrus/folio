using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;

namespace Folio.Tests.Ui;

internal static class WpfTestHost
{
    private static readonly object Gate = new();

    internal static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApplicationResources();
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new Xunit.Sdk.XunitException(error.ToString());
        }
    }

    internal static void EnsureApplicationResources()
    {
        lock (Gate)
        {
            if (Application.Current is null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            if (Application.Current!.Resources.Contains("PaperElevatedBrush"))
            {
                return;
            }

            string appXaml = File.ReadAllText(Path.Combine(UiInventory.FindAppDirectory(), "App.xaml"));
            XDocument document = XDocument.Parse(appXaml);
            XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            XElement? resources = document.Root?.Element(presentation + "Application.Resources");
            if (resources is null)
            {
                throw new InvalidOperationException("App.xaml has no resources.");
            }

            var dictionary = new XElement(presentation + "ResourceDictionary",
                new XAttribute("xmlns", presentation.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "x", x.NamespaceName),
                resources.Elements());
            var parsed = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
            Application.Current.Resources.MergedDictionaries.Add(parsed);
        }
    }

    internal static string TempFolder(string prefix)
    {
        string root = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
