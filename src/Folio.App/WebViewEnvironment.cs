using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Folio.App;

/// <summary>
/// Lazily creates a single shared CoreWebView2Environment for the process,
/// backed by a user data folder under %LOCALAPPDATA%\Folio so the
/// WebView2 runtime files never end up next to the (possibly single-file,
/// possibly read-only) Folio.exe.
/// </summary>
public static class WebViewEnvironment
{
    private static Task<CoreWebView2Environment>? _environmentTask;

    public static Task<CoreWebView2Environment> GetAsync()
    {
        _environmentTask ??= CreateAsync();
        return _environmentTask;
    }

    private static async Task<CoreWebView2Environment> CreateAsync()
    {
        string userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Folio",
            "WebView2UserData");

        Directory.CreateDirectory(userDataFolder);

        return await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
    }
}
