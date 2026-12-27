using System.Windows;

namespace Folio.App;

internal static class SessionRoundUi
{
    internal static bool? ConfirmOverrideForTests { get; set; }

    internal static bool ConfirmStopAndClose(Window owner)
    {
        if (ConfirmOverrideForTests is { } forced)
        {
            return forced;
        }

        MessageBoxResult answer = MessageBox.Show(
            owner,
            "A round is still running. Stop it and close this window?",
            "Folio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }
}
