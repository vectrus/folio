using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;

namespace Folio.App.Theme;

/// <summary>Header of a session window: the document title, with the models in smaller text below it.</summary>
internal static class SessionHeader
{
    internal static void Show(TextBlock target, string title, string detail)
    {
        target.Inlines.Clear();
        target.Inlines.Add(new Run(title));
        target.Inlines.Add(new LineBreak());
        var line = new Run(detail) { FontSize = 12, FontWeight = FontWeights.Normal };
        line.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        target.Inlines.Add(line);
        target.ToolTip = $"{title}\n{detail}";
    }
}

/// <summary>Shows an enum value as words: ModelDefault becomes "Model default".</summary>
public sealed partial class EnumWordsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string words = WordStart().Replace(value?.ToString() ?? string.Empty, " ");
        return words.Length < 2 ? words : words[..1] + words[1..].ToLowerInvariant();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex WordStart();
}
