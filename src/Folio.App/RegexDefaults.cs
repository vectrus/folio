using System.Runtime.CompilerServices;

namespace Folio.App;

internal static class RegexDefaults
{
    /// <summary>
    /// Imported text can make a pattern run for a very long time. This limit holds for every Regex
    /// that sets none itself, and must be in place before the first one is made.
    /// </summary>
    [ModuleInitializer]
    internal static void Set() =>
        AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(10));
}
