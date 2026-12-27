using System.Windows;
using System.Windows.Media;

namespace Folio.App.Voice;

public enum VoiceLevel
{
    Quiet,
    TooSoft,
    Good,
    TooLoud,
}

/// <summary>
/// The live level in words. Speech peaks lie about 12 decibels above its average, so "too soft" starts at the same
/// voice as in <see cref="SoundCheck"/>.
/// </summary>
public static class VoiceLevels
{
    public const double QuietDb = -45;
    public const double SoftDb = -22;
    public const double LoudDb = -2;

    public static VoiceLevel Of(double peakDb) =>
        peakDb >= LoudDb ? VoiceLevel.TooLoud
        : peakDb >= SoftDb ? VoiceLevel.Good
        : peakDb >= QuietDb ? VoiceLevel.TooSoft
        : VoiceLevel.Quiet;

    public static string Words(VoiceLevel level) => level switch
    {
        VoiceLevel.TooLoud => "Too loud",
        VoiceLevel.Good => "Good",
        VoiceLevel.TooSoft => "Too soft",
        _ => "Say something",
    };
}

/// <summary>A bar for the live level, with a line where good begins and where too loud begins.</summary>
public sealed class LevelMeter : FrameworkElement
{
    private const double LowestDb = -60;
    private static readonly Brush Track = Frozen(0xE9, 0xE6, 0xE1);
    private static readonly Brush Mark = Frozen(0x5C, 0x66, 0x75);
    private static readonly Brush Soft = Frozen(0xB4, 0x6A, 0x00);
    private static readonly Brush Good = Frozen(0x0F, 0x76, 0x6E);
    private static readonly Brush Loud = Frozen(0xB4, 0x23, 0x18);

    private double _db = LowestDb;
    private VoiceLevel _level;

    /// <param name="db">How long the bar is now.</param>
    /// <param name="level">Its colour, which follows the words beside it.</param>
    public void Show(double db, VoiceLevel level)
    {
        _db = db;
        _level = level;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        double At(double db) => width * Math.Clamp((db - LowestDb) / -LowestDb, 0, 1);

        drawing.DrawRoundedRectangle(Track, null, new Rect(0, 0, width, height), 3, 3);
        Brush fill = _level switch
        {
            VoiceLevel.TooLoud => Loud,
            VoiceLevel.Good => Good,
            _ => Soft,
        };
        drawing.DrawRoundedRectangle(fill, null, new Rect(0, 0, At(_db), height), 3, 3);
        foreach (double db in new[] { VoiceLevels.SoftDb, VoiceLevels.LoudDb })
        {
            drawing.DrawRectangle(Mark, null, new Rect(At(db), 0, 1, height));
        }
    }

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
