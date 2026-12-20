namespace Folio.App.Ingest;

/// <summary>
/// What an import is doing right now. <see cref="Fraction"/> is 0..1 when the work can be measured
/// (for example pages read by a vision model); null means "busy, length unknown".
/// </summary>
public sealed record ImportProgress(string Message, double? Fraction = null);

/// <summary>An OCR engine that can tell the UI what it is doing. The ingest service attaches the reporter.</summary>
public interface IOcrProgressSource
{
    IProgress<ImportProgress>? Progress { get; set; }
}

internal static class ProgressText
{
    /// <summary>"about 4 min left" from the time per finished page; empty until one page is done.</summary>
    public static string Remaining(TimeSpan elapsed, int done, int total)
    {
        if (done <= 0 || done >= total)
        {
            return string.Empty;
        }

        TimeSpan left = TimeSpan.FromTicks(elapsed.Ticks / done * (total - done));
        return left.TotalMinutes >= 1.5
            ? $", about {Math.Round(left.TotalMinutes):0} min left"
            : ", under 2 min left";
    }
}
