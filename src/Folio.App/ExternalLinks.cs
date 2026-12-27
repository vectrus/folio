using System.Diagnostics;
using System.IO;

namespace Folio.App;

/// <summary>
/// The only way Folio hands an address or file from a document to Windows. Sources come from the web,
/// so a link may not start a program or open an odd protocol.
/// </summary>
public static class ExternalLinks
{
    private static readonly HashSet<string> SafeFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".txt", ".csv",
        ".docx", ".xlsx", ".pptx", ".epub", ".mp3", ".wav", ".mp4",
    };

    public static bool IsSafeAddress(string? target) =>
        Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto);

    /// <summary>A document next to the open file. Programs, scripts and network shares are refused.</summary>
    public static bool IsSafeFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.StartsWith(@"\\", StringComparison.Ordinal) &&
        SafeFileExtensions.Contains(Path.GetExtension(path));

    public static bool TryOpen(string? target)
    {
        if (!IsSafeAddress(target))
        {
            return false;
        }

        return Start(new Uri(target!).AbsoluteUri);
    }

    public static bool TryOpenFile(string? path) =>
        IsSafeFile(path) && File.Exists(path) && Start(path!);

    private static bool Start(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("ExternalLinks", ex);
            return false;
        }
    }
}
