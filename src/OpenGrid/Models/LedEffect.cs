using Avalonia.Media;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Models;

public enum LedEffectType
{
    Rpm,
    RpmGradient,
    PitLimiter,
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

/// <summary>
/// Base model for an LED effect inside a preset. Concrete effects own their
/// configuration, normalization and evaluation (similar to bass shaker effects).
/// </summary>
public abstract class LedEffect
{
    public abstract LedEffectType Type { get; }

    public bool IsEnabled { get; set; } = true;

    public abstract LedEffect Clone();

    /// <summary>Normalizes persisted/user-edited values for the configured LED count.</summary>
    public virtual void Normalize(int ledCount) { }

    /// <summary>Applies this effect to the target frame. Returns flicker settings when active.</summary>
    public abstract LedEffectFlicker? Apply(
        IList<Color> leds,
        TelemetryRecord telemetry,
        int ledCount,
        float redlinePercent,
        string effectKey);

    /// <summary>Applies initial/no-telemetry state. Returns true when effect is enabled/meaningful.</summary>
    public virtual bool ApplyInitial(IList<Color> leds, int ledCount) => IsEnabled;

    public static LedEffect CreateDefault(LedEffectType type, int ledCount) => type switch
    {
        LedEffectType.Rpm => new RpmSegmentedLedEffect
        {
            Segments = RpmLedSegment.CreateDefault(ledCount),
        },
        LedEffectType.RpmGradient => new RpmGradientLedEffect
        {
            GradientStops = RpmGradientStop.CreateDefault(),
        },
        LedEffectType.PitLimiter => new PitLimiterLedEffect
        {
            StaticLeds = Enumerable.Repeat(LedColorPalette.Red, Math.Max(1, ledCount)).ToList(),
            StaticFlicker = true,
            StaticFlickerMs = RpmLedSegment.DefaultFlickerMs,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported LED effect type."),
    };
}

public sealed record LedEffectFlicker(string Id, int IntervalMs);

public sealed class RpmSegmentedLedEffect : LedEffect
{
    private List<RpmLedSegment> _segments = [];

    public override LedEffectType Type => LedEffectType.Rpm;

    public List<RpmLedSegment> Segments
    {
        get => _segments;
        set => _segments = value ?? [];
    }

    public override LedEffect Clone() => new RpmSegmentedLedEffect
    {
        IsEnabled = IsEnabled,
        Segments = Segments
            .Where(static segment => segment is not null)
            .Select(static segment => new RpmLedSegment
            {
                ThresholdPercent = segment.ThresholdPercent,
                Flicker = segment.Flicker,
                FlickerMs = segment.FlickerMs,
                Leds = segment.Leds.Select(static led => new Color(led.A, led.R, led.G, led.B)).ToList(),
            })
            .ToList(),
    };

    public override void Normalize(int ledCount)
    {
        if (Segments.Count == 0)
        {
            Segments = RpmLedSegment.CreateDefault(Math.Max(1, ledCount));
            return;
        }

        Segments = RpmLedSegment.Normalize(Segments, Math.Max(1, ledCount));
    }

    public override bool ApplyInitial(IList<Color> leds, int ledCount)
    {
        var firstFrame = RpmLedSegment.Normalize(Segments, ledCount).FirstOrDefault();
        if (firstFrame is not null)
        {
            OverlayFrame(leds, firstFrame.Leds);
        }

        return true;
    }

    public override LedEffectFlicker? Apply(IList<Color> leds, TelemetryRecord telemetry, int ledCount, float redlinePercent, string effectKey)
    {
        var frame = SelectActiveFrame(redlinePercent, RpmLedSegment.Normalize(Segments, ledCount));
        if (frame is null)
        {
            return null;
        }

        OverlayFrame(leds, frame.Leds);
        return frame.Flicker
            ? new LedEffectFlicker($"{effectKey}:{frame.ThresholdPercent}", frame.FlickerMs)
            : null;
    }

    internal static RpmLedSegment? SelectActiveFrame(float thresholdPercent, IReadOnlyList<RpmLedSegment> segments)
    {
        RpmLedSegment? active = null;
        foreach (var segment in segments)
        {
            if (thresholdPercent < segment.ThresholdPercent)
            {
                break;
            }

            active = segment;
        }

        return active;
    }

    internal static void OverlayFrame(IList<Color> leds, IReadOnlyList<Color> frame)
    {
        for (var i = 0; i < leds.Count && i < frame.Count; i++)
        {
            if (frame[i] != RpmLedSegment.OffLed)
            {
                leds[i] = frame[i];
            }
        }
    }
}

public sealed class RpmGradientLedEffect : LedEffect
{
    private List<RpmGradientStop> _gradientStops = [];

    public override LedEffectType Type => LedEffectType.RpmGradient;

    public List<RpmGradientStop> GradientStops
    {
        get => _gradientStops;
        set => _gradientStops = value ?? [];
    }

    public bool GradientFlicker { get; set; }
    public int GradientFlickerThresholdPercent { get; set; } = RpmGradientStop.MaxThresholdPercent;
    public int GradientFlickerMs { get; set; } = RpmLedSegment.DefaultFlickerMs;

    public override LedEffect Clone() => new RpmGradientLedEffect
    {
        IsEnabled = IsEnabled,
        GradientStops = GradientStops.Where(static stop => stop is not null).Select(static stop => stop.Clone()).ToList(),
        GradientFlicker = GradientFlicker,
        GradientFlickerThresholdPercent = GradientFlickerThresholdPercent,
        GradientFlickerMs = GradientFlickerMs,
    };

    public override void Normalize(int ledCount)
    {
        GradientStops = RpmGradientStop.Normalize(GradientStops);
        GradientFlickerThresholdPercent = Math.Clamp(GradientFlickerThresholdPercent, RpmGradientStop.MinThresholdPercent, RpmGradientStop.MaxThresholdPercent);
        GradientFlickerMs = Math.Clamp(GradientFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs);
    }

    public override LedEffectFlicker? Apply(IList<Color> leds, TelemetryRecord telemetry, int ledCount, float redlinePercent, string effectKey)
    {
        var color = RpmGradientStop.GetColor(RpmGradientStop.Normalize(GradientStops), redlinePercent);
        var litCount = Math.Min(ledCount, (int)Math.Floor(redlinePercent / 100f * ledCount));
        for (var led = 0; led < litCount; led++)
        {
            leds[led] = color;
        }

        var flashAt = Math.Clamp(GradientFlickerThresholdPercent, RpmGradientStop.MinThresholdPercent, RpmGradientStop.MaxThresholdPercent);
        if (GradientFlicker && redlinePercent >= flashAt)
        {
            return new LedEffectFlicker($"gradient:{effectKey}:{flashAt}", Math.Clamp(GradientFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs));
        }

        return null;
    }
}

public sealed class PitLimiterLedEffect : LedEffect
{
    public override LedEffectType Type => LedEffectType.PitLimiter;

    public List<Color> StaticLeds { get; set; } = [];
    public bool StaticFlicker { get; set; }
    public int StaticFlickerMs { get; set; } = RpmLedSegment.DefaultFlickerMs;

    public override LedEffect Clone() => new PitLimiterLedEffect
    {
        IsEnabled = IsEnabled,
        StaticLeds = StaticLeds.Select(static led => new Color(led.A, led.R, led.G, led.B)).ToList(),
        StaticFlicker = StaticFlicker,
        StaticFlickerMs = StaticFlickerMs,
    };

    public override void Normalize(int ledCount)
    {
        StaticLeds = NormalizeStaticLeds(StaticLeds, Math.Max(1, ledCount));
        StaticFlickerMs = Math.Clamp(StaticFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs);
    }

    public override LedEffectFlicker? Apply(IList<Color> leds, TelemetryRecord telemetry, int ledCount, float redlinePercent, string effectKey)
    {
        if (!telemetry.IsPitLimiterOn)
        {
            return null;
        }

        var frame = NormalizeStaticFrame(StaticLeds, ledCount);
        RpmSegmentedLedEffect.OverlayFrame(leds, frame);
        if (StaticFlicker)
        {
            return new LedEffectFlicker($"pit:{effectKey}", Math.Clamp(StaticFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs));
        }

        return null;
    }

    internal static List<Color> NormalizeStaticLeds(IEnumerable<Color>? leds, int ledCount)
    {
        var target = Math.Max(1, ledCount);
        var source = leds?.ToList() ?? [];
        if (source.Count == 0)
        {
            return Enumerable.Repeat(LedColorPalette.Red, target).ToList();
        }

        // Preserve exact frame layout; missing LEDs are off (do not auto-fill).
        return Enumerable.Range(0, target)
            .Select(i => i < source.Count ? source[i] : RpmLedSegment.OffLed)
            .ToList();
    }

    internal static List<Color> NormalizeStaticFrame(IReadOnlyList<Color>? leds, int ledCount)
    {
        var count = Math.Max(1, ledCount);
        if (leds is null || leds.Count == 0)
        {
            return Enumerable.Repeat(RpmLedSegment.OffLed, count).ToList();
        }

        var source = leds.ToList();
        if (source.Count == count)
        {
            return source;
        }

        if (source.Count < count)
        {
            var nonOff = source.Where(c => c != RpmLedSegment.OffLed).Distinct().ToList();
            // Uniform frame expands to fill all slots (MOZA button 10-slot mapping).
            if (nonOff.Count == 1 && source.All(c => c != RpmLedSegment.OffLed))
            {
                var fill = nonOff[0];
                return Enumerable.Range(0, count).Select(i => i < source.Count ? source[i] : fill).ToList();
            }

            return Enumerable.Range(0, count)
                .Select(i => i < source.Count ? source[i] : RpmLedSegment.OffLed)
                .ToList();
        }

        return source.Take(count).ToList();
    }
}
