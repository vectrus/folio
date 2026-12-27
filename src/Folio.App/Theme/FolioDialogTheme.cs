using System.Windows;

namespace Folio.App.Theme;

internal static class FolioDialogTheme
{
    internal static void Apply(Window window)
    {
        if (Application.Current is not null)
        {
            FolioTheme.Apply(window);
        }
    }
}
