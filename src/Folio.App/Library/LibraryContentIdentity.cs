using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Folio.App.Library;

/// <summary>
/// Stable identity for library and memory content. Same file, URL, paste, or body
/// should resolve to one stored copy.
/// </summary>
public static class LibraryContentIdentity
{
    public static string Hash(string? markdown)
    {
        string normalized = Normalize(markdown);
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes);
    }

    public static string Normalize(string? markdown)
    {
        string text = markdown ?? string.Empty;
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    public static bool SameContent(string? left, string? right) =>
        string.Equals(Hash(left), Hash(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the text has this hash, or when no hash is known.</summary>
    public static bool HasHash(string? markdown, string? hash) =>
        string.IsNullOrWhiteSpace(hash) || string.Equals(Hash(markdown), hash, StringComparison.OrdinalIgnoreCase);

    public static string? NormalizeHint(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
        {
            return null;
        }

        string trimmed = hint.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("pasted:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.Contains('\\') || trimmed.Contains('/') || Path.IsPathRooted(trimmed))
        {
            try
            {
                return Path.GetFullPath(trimmed);
            }
            catch
            {
                return trimmed;
            }
        }

        return null;
    }

    public static bool HintsMatch(string? left, string? right)
    {
        string? a = NormalizeHint(left);
        string? b = NormalizeHint(right);
        return a is not null &&
               b is not null &&
               string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
