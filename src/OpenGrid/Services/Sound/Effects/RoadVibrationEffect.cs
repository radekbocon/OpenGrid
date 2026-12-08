using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Converts per-wheel suspension motion into a continuous road texture. Games
/// that expose suspension velocity use it directly; otherwise velocity is
/// estimated from successive suspension travel samples.
/// </summary>
public sealed class RoadVibrationEffect : BassShakerEffect
{
    private const double ReferenceSuspensionVelocity = 1.5;
    private const double MinimumSampleIntervalSeconds = 0.001;
    private const double MaximumSampleIntervalSeconds = 0.1;

    private TireStats? _lastTravel;
    private DateTime _lastTimestamp;

    public RoadVibrationEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveTarget(TelemetryRecord telemetry)
    {
        var travel = telemetry.SuspensionTravel;
        var velocity = telemetry.SuspensionVelocity;
        var intensity = velocity is { } suspensionVelocity
            ? GetMaximumSelectedVelocity(suspensionVelocity)
            : GetDerivedVelocity(telemetry.Timestamp, travel);

        _lastTravel = travel;
        _lastTimestamp = telemetry.Timestamp;

        return Normalize(intensity, ReferenceSuspensionVelocity);
    }

    public override void Reset()
    {
        base.Reset();
        _lastTravel = null;
        _lastTimestamp = default;
    }

    private double GetDerivedVelocity(DateTime timestamp, TireStats? travel)
    {
        if (travel is not { } currentTravel || _lastTravel is not { } previousTravel)
        {
            return 0;
        }

        var interval = (timestamp - _lastTimestamp).TotalSeconds;
        if (interval < MinimumSampleIntervalSeconds || interval > MaximumSampleIntervalSeconds)
        {
            return 0;
        }

        var velocity = new TireStats(
            (float)(Math.Abs(currentTravel.FrontLeft - previousTravel.FrontLeft) / interval),
            (float)(Math.Abs(currentTravel.FrontRight - previousTravel.FrontRight) / interval),
            (float)(Math.Abs(currentTravel.RearLeft - previousTravel.RearLeft) / interval),
            (float)(Math.Abs(currentTravel.RearRight - previousTravel.RearRight) / interval));
        return GetMaximumSelectedVelocity(velocity);
    }

    private double GetMaximumSelectedVelocity(TireStats velocity)
    {
        var maximum = 0.0;
        if (Mapping.Wheels.Includes(WheelSelection.FrontLeft))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.FrontLeft));
        if (Mapping.Wheels.Includes(WheelSelection.FrontRight))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.FrontRight));
        if (Mapping.Wheels.Includes(WheelSelection.RearLeft))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.RearLeft));
        if (Mapping.Wheels.Includes(WheelSelection.RearRight))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.RearRight));
        return maximum;
    }

    private static double GetFiniteMagnitude(float value) =>
        float.IsFinite(value) ? Math.Abs(value) : 0;
}
