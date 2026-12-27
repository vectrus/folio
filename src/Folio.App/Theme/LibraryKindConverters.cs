using System.Globalization;
using System.Windows.Data;
using Folio.App.Library;

namespace Folio.App.Theme;

/// <summary>Icon for a library item kind (Segoe Fluent Icons).</summary>
public sealed class LibraryKindGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        LibraryItemKind.Research => "\uE721",
        LibraryItemKind.RedTeam => "\uE7BA",
        LibraryItemKind.Discuss => "\uE8BD",
        LibraryItemKind.Blog => "\uE70F",
        LibraryItemKind.Note => "\uE70B",
        _ => "\uE8A5",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>Readable name for a library item kind.</summary>
public sealed class LibraryKindLabelConverter : IValueConverter
{
    public static string Label(LibraryItemKind kind) => kind switch
    {
        LibraryItemKind.RedTeam => "Red-team",
        LibraryItemKind.Summarize => "Summary",
        LibraryItemKind.Discuss => "Discussion",
        LibraryItemKind.Blog => "Blog post",
        _ => kind.ToString(),
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LibraryItemKind kind ? Label(kind) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
