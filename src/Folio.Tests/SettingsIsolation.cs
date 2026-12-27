using System.Runtime.CompilerServices;
using Folio.App;

namespace Folio.Tests;

internal static class SettingsIsolation
{
    internal static string DirectoryPath { get; } =
        Path.Combine(Path.GetTempPath(), "Folio-test-settings", Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void Init()
    {
        Directory.CreateDirectory(DirectoryPath);
        AppSettings.UseSettingsDirectoryForTests(DirectoryPath);
        SettingsWindow.SuppressNetworkRefreshForTests = true;
    }

    internal static void ResetFolder()
    {
        Directory.CreateDirectory(DirectoryPath);
        foreach (string file in Directory.GetFiles(DirectoryPath))
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Delete(file);
                    break;
                }
                catch (IOException) when (attempt < 8)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
    }
}
