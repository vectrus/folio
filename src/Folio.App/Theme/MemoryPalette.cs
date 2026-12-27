using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Folio.App.Library;

namespace Folio.App.Theme;

/// <summary>
/// Group colours for memory. Same colours and same ranking as assignColors in Assets/memory-map/map.js,
/// so a project has one colour in the list, the details, and the map.
/// </summary>
internal sealed class MemoryPalette
{
    private static readonly Color[] Colors =
    [
        Color.FromRgb(0x0F, 0x76, 0x6E),
        Color.FromRgb(0x2B, 0x6C, 0xB0),
        Color.FromRgb(0xB4, 0x53, 0x09),
        Color.FromRgb(0xBE, 0x3A, 0x63),
        Color.FromRgb(0x5B, 0x3A, 0x8C),
        Color.FromRgb(0x4D, 0x7C, 0x0F),
    ];

    private static readonly Brush Other = Frozen(Color.FromRgb(0x5C, 0x66, 0x75));
    private readonly Dictionary<string, Brush> _brushes = new(StringComparer.Ordinal);

    internal static MemoryPalette ByProject(IEnumerable<GeometricMemoryNode> nodes) =>
        new(nodes, n => n.ProjectId, n => n.ProjectName);

    internal static MemoryPalette ByTheme(IEnumerable<GeometricMemoryNode> nodes) =>
        new(nodes, ThemeKey, n => n.ClusterLabel ?? "Theme");

    internal static string ThemeKey(GeometricMemoryNode node) =>
        string.IsNullOrEmpty(node.ClusterId) ? node.ProjectId : node.ClusterId;

    private MemoryPalette(
        IEnumerable<GeometricMemoryNode> nodes,
        Func<GeometricMemoryNode, string> key,
        Func<GeometricMemoryNode, string> name)
    {
        var ranked = nodes
            .GroupBy(key, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => name(g.Last()), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        for (int i = 0; i < ranked.Count; i++)
        {
            _brushes[ranked[i].Key] = i < Colors.Length ? Frozen(Colors[i]) : Other;
        }
    }

    internal Brush For(string key) => _brushes.TryGetValue(key, out var brush) ? brush : Other;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Colour dot for a project group in the memory list.</summary>
public sealed class MemoryGroupBrushConverter : IValueConverter
{
    internal MemoryPalette? Palette { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is CollectionViewGroup { ItemCount: > 0 } group && group.Items[0] is GeometricMemoryNode node && Palette is not null
            ? Palette.For(node.ProjectId)
            : Brushes.Gray;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
