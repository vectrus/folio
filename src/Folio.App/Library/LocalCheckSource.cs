using System.Security.Cryptography;
using System.Text;
using Folio.App.Science;

namespace Folio.App.Library;

/// <summary>A local science check as a session source, so a model does not redo the arithmetic.</summary>
public static class LocalCheckSource
{
    public const string HintPrefix = "local-check:";

    public const string Instruction =
        "A local science check is attached under Session sources. Prefer it for numbers, units, and named constants, " +
        "and do not recompute those values. Qualitative claims still need sources. A numerical check is not a proof.";

    public static SessionSource From(ScienceCheckReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        string markdown = report.ToMarkdown();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(markdown)))[..16].ToLowerInvariant();
        return new SessionSource(
            $"Science check of {report.Document}, {report.Scope}",
            SessionSourceKind.LocalCheck,
            markdown,
            hint: HintPrefix + hash);
    }

    public static bool IsLocalCheckHint(string? hint) =>
        hint is not null && hint.StartsWith(HintPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsAttached(SessionSourceBag bag) =>
        bag.Sources.Any(s => s.Kind == SessionSourceKind.LocalCheck);

    /// <summary>Empty without an attached check, so the prompt stays as it was.</summary>
    public static string InstructionFor(SessionSourceBag bag, bool preferLocalCheck) =>
        preferLocalCheck && IsAttached(bag) ? Instruction : string.Empty;
}
