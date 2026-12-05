using Avalonia.Media;

namespace OpenGrid.Models;

/// <summary>
/// One effect inside an LED preset. Effects are stored and evaluated in list
/// order, so later effects can override LEDs set by earlier ones.
/// </summary>
public class LedEffectSettings
{
    private List<RpmLedSegment> _rpmSegments = [];
    private List<RpmGradientStop> _gradientStops = [];

    public LedEffectType Type { get; set; } = LedEffectType.Rpm;

    public bool IsEnabled { get; set; } = true;

    public List<RpmLedSegment> RpmSegments
    {
        get => _rpmSegments;
        set => _rpmSegments = value ?? [];
    }

    /// <summary>Colour stops for <see cref="LedEffectType.RpmGradient"/>.</summary>
    public List<RpmGradientStop> GradientStops
    {
        get => _gradientStops;
        set => _gradientStops = value ?? [];
    }

    /// <summary>Flash the lit LEDs once this redline percentage is reached.</summary>
    public bool GradientFlicker { get; set; }

    public int GradientFlickerThresholdPercent { get; set; } = RpmGradientStop.MaxThresholdPercent;

    public int GradientFlickerMs { get; set; } = RpmLedSegment.DefaultFlickerMs;

    /// <summary>Static frame used by trigger-based effects (e.g. pit limiter).</summary>
    public List<Color> StaticLeds { get; set; } = [];

    public bool StaticFlicker { get; set; }

    public int StaticFlickerMs { get; set; } = RpmLedSegment.DefaultFlickerMs;

    public LedEffectSettings Clone()
    {
        return new LedEffectSettings
        {
            Type = Type,
            IsEnabled = IsEnabled,
            RpmSegments = RpmSegments
                .Where(static segment => segment is not null)
                .Select(static segment => new RpmLedSegment
                {
                    ThresholdPercent = segment.ThresholdPercent,
                    Flicker = segment.Flicker,
                    FlickerMs = segment.FlickerMs,
                    Leds = segment.Leds
                        .Select(static led => new Color(led.A, led.R, led.G, led.B))
                        .ToList(),
                })
                .ToList(),
            GradientStops = GradientStops
                .Where(static stop => stop is not null)
                .Select(static stop => stop.Clone())
                .ToList(),
            GradientFlicker = GradientFlicker,
            GradientFlickerThresholdPercent = GradientFlickerThresholdPercent,
            GradientFlickerMs = GradientFlickerMs,
            StaticLeds = StaticLeds
                .Select(static led => new Color(led.A, led.R, led.G, led.B))
                .ToList(),
            StaticFlicker = StaticFlicker,
            StaticFlickerMs = StaticFlickerMs,
        };
    }
}

public static class LedEffectTypeExtensions
{
    public static string GetDisplayName(this LedEffectType type) => type switch
    {
        LedEffectType.Rpm => "Segmented RPM",
        LedEffectType.RpmGradient => "RPM Gradient",
        LedEffectType.PitLimiter => "Speed Limiter",
        _ => type.ToString(),
    };
}
