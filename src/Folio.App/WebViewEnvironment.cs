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
    private static readonly object Gate = new();
    private static Task<CoreWebView2Environment>? _environmentTask;
    private static int _ownerThreadId;

    public static Task<CoreWebView2Environment> GetAsync()
    {
        lock (Gate)
        {
            int threadId = Environment.CurrentManagedThreadId;
            if (_environmentTask is null
                || _ownerThreadId != threadId
                || _environmentTask.IsCanceled
                || _environmentTask.IsFaulted)
            {
                _ownerThreadId = threadId;
                _environmentTask = CreateAsync();
            }

            return _environmentTask;
        }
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
