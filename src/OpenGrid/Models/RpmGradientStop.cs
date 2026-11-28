using Avalonia.Media;

namespace OpenGrid.Models;

/// <summary>
/// One colour in an RPM gradient, anchored at a percentage of the car's redline.
/// Colours between stops are interpolated, so the strip changes smoothly as
/// revs rise instead of jumping between complete frames.
/// </summary>
public sealed class RpmGradientStop
{
    public const int MinThresholdPercent = 1;
    public const int MaxThresholdPercent = 100;

    public int ThresholdPercent { get; set; } = MaxThresholdPercent;

    public Color Color { get; set; } = LedColorPalette.Red;

    public RpmGradientStop()
    {
    }

    public RpmGradientStop(int thresholdPercent, Color color)
    {
        ThresholdPercent = thresholdPercent;
        Color = color;
    }

    public RpmGradientStop Clone() => new(ThresholdPercent, new Color(Color.A, Color.R, Color.G, Color.B));

    /// <summary>
    /// Orders stops by threshold, clamps them to a valid range and falls back
    /// to the built-in shift-light ramp when none were configured.
    /// </summary>
    public static List<RpmGradientStop> Normalize(IEnumerable<RpmGradientStop>? stops)
    {
        var source = stops?.Where(static stop => stop is not null).ToList();
        if (source is null || source.Count == 0)
        {
            return CreateDefault();
        }

        return source
            .OrderBy(static stop => stop.ThresholdPercent)
            .Select(static stop => new RpmGradientStop(
                Math.Clamp(stop.ThresholdPercent, MinThresholdPercent, MaxThresholdPercent),
                new Color(stop.Color.A, stop.Color.R, stop.Color.G, stop.Color.B)))
            .ToList();
    }

    /// <summary>
    /// Default green to amber to red shift-light ramp.
    /// </summary>
    public static List<RpmGradientStop> CreateDefault() =>
    [
        new(70, LedColorPalette.Green),
        new(85, LedColorPalette.Amber),
        new(100, LedColorPalette.Red),
    ];

    /// <summary>
    /// Resolves the gradient colour at a redline percentage. Values outside
    /// the configured range use the nearest stop's colour.
    /// </summary>
    public static Color GetColor(IReadOnlyList<RpmGradientStop> stops, float thresholdPercent)
    {
        if (stops.Count == 0)
        {
            return RpmLedSegment.OffLed;
        }

        if (stops.Count == 1 || thresholdPercent <= stops[0].ThresholdPercent)
        {
            return stops[0].Color;
        }

        if (thresholdPercent >= stops[^1].ThresholdPercent)
        {
            return stops[^1].Color;
        }

        for (var i = 1; i < stops.Count; i++)
        {
            var next = stops[i];
            if (thresholdPercent > next.ThresholdPercent)
            {
                continue;
            }

            var previous = stops[i - 1];
            var span = next.ThresholdPercent - previous.ThresholdPercent;
            var fraction = span <= 0 ? 0f : (thresholdPercent - previous.ThresholdPercent) / span;
            return Interpolate(previous.Color, next.Color, fraction);
        }

        return stops[^1].Color;
    }

    private static Color Interpolate(Color from, Color to, float fraction)
    {
        var t = Math.Clamp(fraction, 0f, 1f);
        return new Color(
            Lerp(from.A, to.A, t),
            Lerp(from.R, to.R, t),
            Lerp(from.G, to.G, t),
            Lerp(from.B, to.B, t));
    }

    private static byte Lerp(byte from, byte to, float fraction) =>
        (byte)Math.Clamp(
            Math.Round(from + (to - from) * fraction, MidpointRounding.AwayFromZero),
            0,
            255);
}
