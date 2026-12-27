using System.Text.RegularExpressions;

namespace Folio.App.Ai;

internal static class AiResponseText
{
    private static readonly Regex LeadingThink = new(
        @"^\s*<think>.*?</think>\s*",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string VisibleAnswer(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return LeadingThink.Replace(text, string.Empty);
    }

    public static string ThinkingUsedOutputMessage(string connectionName) =>
        $"{connectionName} used its output for thinking and returned no visible text. " +
        "Lower the effort or raise Max output tokens. Folio did not ask it to continue.";
}
